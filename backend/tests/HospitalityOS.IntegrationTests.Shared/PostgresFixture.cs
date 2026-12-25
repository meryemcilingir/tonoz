using System.Globalization;
using System.Text;
using DotNet.Testcontainers.Builders;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// One PostgreSQL container per test run (docs/01-architecture/observability-and-testing.md §3), initialised by the
/// production role script, migrated once through the real startup path (<c>Database:MigrateOnStartup</c> with
/// <c>hos_migrator</c>), and shared by every test class of the assembly. Tests isolate their data by creating their own
/// tenants with fresh ids, so they can run in parallel against one database.
/// </summary>
/// <remarks>Register per test assembly: <c>[assembly: AssemblyFixture(typeof(PostgresFixture))]</c>.</remarks>
public class PostgresFixture : IAsyncLifetime
{
    /// <summary>Same image as docker-compose.yml.</summary>
    public const string Image = "postgres:18-alpine";

    private const string DatabaseName = "hospitality_os";
    private const string InitScript = "Database/01-roles.sh";

    // Every test project starts its own container and they run in parallel; on a busy machine opening a connection can
    // take longer than Npgsql's default of 15 s.
    private const int ConnectTimeoutSeconds = 60;

    /// <summary>
    /// Pool bounds per connection string (each host's data sources and the test code's own pools inherit them). Every
    /// test class can start its own host, so the container's slot use is "hosts alive at once × (app + platform)" plus
    /// the test code's pools; the run measures the peak and writes it to <see cref="ConnectionReportFileName"/>.
    /// The app pool stays above the largest parallel burst of a test (40 outbox writes, 20 bookings), so a request that
    /// needs a second connection while holding one never waits on a pool its own burst exhausted.
    /// </summary>
    public const int AppPoolSize = 50;
    public const int PlatformPoolSize = 20;
    public const int MigratorPoolSize = 10;
    public const int SuperuserPoolSize = 20;

    // Idle connections close after a few seconds instead of Npgsql's 300 s, so a finished test's pools give their slots
    // back while the run goes on.
    private const int ConnectionIdleLifetimeSeconds = 10;
    private const int ConnectionPruningIntervalSeconds = 5;

    /// <summary>Peak and after-run connection counts of the run's container (written next to the test assembly).</summary>
    public const string ConnectionReportFileName = "connection-report.md";

    // After the last host is disposed and every pool cleared, the server must be back at the baseline within this time:
    // a disposed pool closes its connections at once, the server only needs a moment to end the backends. Shorter than
    // the idle lifetime above, so an undisposed pool cannot hide by pruning itself before the check.
    private static readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(3);

    // Fresh per run; the container is private to the run and removed afterwards.
    private readonly string _migratorPassword = Guid.NewGuid().ToString("N");
    private readonly string _appPassword = Guid.NewGuid().ToString("N");
    private readonly string _platformPassword = Guid.NewGuid().ToString("N");
    private readonly PostgreSqlContainer _container;
    private ApiFactory? _api;
    private ConnectionSampler? _sampler;
    private int _baseline;

    private readonly IReadOnlyDictionary<string, string>? _apiSettings;

    /// <param name="apiSettings">Configuration of the shared API (e.g. <c>Messaging:Outbox:Enabled=false</c> when another
    /// host of the test must be the only one handling events).</param>
    protected PostgresFixture(IReadOnlyDictionary<string, string> apiSettings)
        : this() => _apiSettings = apiSettings;

    public PostgresFixture()
    {
        var script = Path.Combine(AppContext.BaseDirectory, InitScript);
        if (!File.Exists(script))
        {
            throw new FileNotFoundException("The role init script was not copied to the test output.", script);
        }

        _container = new PostgreSqlBuilder(Image)
            .WithDatabase(DatabaseName)
            .WithUsername("bootstrap")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .WithEnvironment("HOS_MIGRATOR_PASSWORD", _migratorPassword)
            .WithEnvironment("HOS_APP_PASSWORD", _appPassword)
            .WithEnvironment("HOS_PLATFORM_PASSWORD", _platformPassword)
            .WithResourceMapping(FilePath.Of(script), DirectoryPath.Of("/docker-entrypoint-initdb.d/"))
            // PostgreSQL's default 100 slots: the pools are bounded and the run checks that it gives every connection back
            // (CheckConnectionsReturnedAsync); raising the limit would only hide a leak.
            .Build();
    }

    /// <summary>The bootstrap superuser. Bypasses RLS: only for tests that must look past both isolation layers.</summary>
    public string SuperuserConnectionString =>
        Bounded(_container.GetConnectionString(), SuperuserPoolSize);

    /// <summary>Owner role <c>hos_migrator</c> (subject to RLS because every policy is forced).</summary>
    public string MigratorConnectionString => ConnectionStringFor(DatabaseRoles.Migrator, _migratorPassword, MigratorPoolSize);

    /// <summary>Application role <c>hos_app</c>, the role the API uses.</summary>
    public string AppConnectionString => ConnectionStringFor(DatabaseRoles.App, _appPassword, AppPoolSize);

    /// <summary>Platform role <c>hos_platform</c> (BYPASSRLS; rights only on the outbox tables).</summary>
    public string PlatformConnectionString => ConnectionStringFor(DatabaseRoles.Platform, _platformPassword, PlatformPoolSize);

    /// <summary>The shared in-process API, already started and migrated.</summary>
    public ApiFactory Api => _api ?? throw new InvalidOperationException("The fixture is not initialised.");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await WaitForRolesAsync();

        NpgsqlConnection.ClearAllPools();
        _sampler = await ConnectionSampler.StartAsync(_container.GetConnectionString());
        _baseline = await _sampler.CountAsync(CancellationToken.None);

        _api = new ApiFactory(this, migrateOnStartup: true, settings: _apiSettings);
        await _api.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_api is not null)
            {
                await _api.DisposeAsync();
            }

            if (_sampler is not null)
            {
                await CheckConnectionsReturnedAsync(_sampler);
            }
        }
        finally
        {
            if (_sampler is not null)
            {
                await _sampler.DisposeAsync();
            }

            await _container.DisposeAsync();
            GC.SuppressFinalize(this);
        }
    }

    /// <summary>
    /// Leak check (owner, 2026-12-25, when the slot limit was raised): after every host of the run is disposed and the
    /// test code's pools are cleared, the server must be back at the connection count it had before the first host
    /// started. A connection that stays open belongs to a pool nobody disposed or to a connection nobody returned; the
    /// run fails and names it.
    /// </summary>
    private async Task CheckConnectionsReturnedAsync(ConnectionSampler sampler)
    {
        NpgsqlConnection.ClearAllPools();
        var waited = System.Diagnostics.Stopwatch.StartNew();
        var remaining = await sampler.CountAsync(CancellationToken.None);
        while (remaining > _baseline && waited.Elapsed < _drainTimeout)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            NpgsqlConnection.ClearAllPools();
            remaining = await sampler.CountAsync(CancellationToken.None);
        }

        var peak = await sampler.StopAsync();
        var assembly = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? AppDomain.CurrentDomain.FriendlyName;
        var report = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"| {assembly} | {_baseline} | {peak} | {remaining} |");
        await File.AppendAllTextAsync(Path.Combine(AppContext.BaseDirectory, ConnectionReportFileName), report.ToString());

        if (remaining > _baseline)
        {
            var open = await sampler.DescribeAsync(CancellationToken.None);
            throw new InvalidOperationException(
                $"{remaining - _baseline} database connection(s) stayed open after every host was disposed and every pool cleared "
                + $"(baseline {_baseline}, peak {peak}):{Environment.NewLine}{open}");
        }
    }

    /// <summary>An application-role connection string with extra settings (e.g. a pool of one connection).</summary>
    public string AppConnectionStringWith(Action<NpgsqlConnectionStringBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new NpgsqlConnectionStringBuilder(AppConnectionString);
        configure(builder);
        return builder.ConnectionString;
    }

    /// <summary>
    /// A new, empty database in the run's container, prepared like deploy/postgres/init/01-roles.sh prepares the real one
    /// (the roles exist cluster-wide): for tests of the one-shot steps that start from nothing (migrate, seed-templates).
    /// </summary>
    public async Task<EmptyDatabase> CreateEmptyDatabaseAsync(CancellationToken cancellationToken)
    {
        var name = $"empty_{Guid.NewGuid():N}";
        await using (var server = new NpgsqlConnection(SuperuserConnectionString))
        {
            await server.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", server);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var superuser = new NpgsqlConnectionStringBuilder(SuperuserConnectionString) { Database = name }.ConnectionString;
        await using var connection = new NpgsqlConnection(superuser);
        await connection.OpenAsync(cancellationToken);
        await using var grants = new NpgsqlCommand(
            $"""
            REVOKE ALL ON DATABASE "{name}" FROM PUBLIC;
            GRANT CONNECT, CREATE ON DATABASE "{name}" TO hos_migrator;
            GRANT CONNECT ON DATABASE "{name}" TO hos_app;
            GRANT CONNECT ON DATABASE "{name}" TO hos_platform;
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
            ALTER DEFAULT PRIVILEGES FOR ROLE hos_migrator GRANT USAGE ON SCHEMAS TO hos_app;
            ALTER DEFAULT PRIVILEGES FOR ROLE hos_migrator GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO hos_app;
            ALTER DEFAULT PRIVILEGES FOR ROLE hos_migrator GRANT USAGE, SELECT ON SEQUENCES TO hos_app;
            """,
            connection);
        await grants.ExecuteNonQueryAsync(cancellationToken);

        string In(string connectionString) => new NpgsqlConnectionStringBuilder(connectionString) { Database = name }.ConnectionString;
        return new EmptyDatabase(name, superuser, In(MigratorConnectionString), In(AppConnectionString), In(PlatformConnectionString));
    }

    private string ConnectionStringFor(string role, string password, int poolSize) =>
        Bounded(new NpgsqlConnectionStringBuilder(SuperuserConnectionString) { Username = role, Password = password }.ConnectionString, poolSize);

    private static string Bounded(string connectionString, int poolSize) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            Timeout = ConnectTimeoutSeconds,
            MaxPoolSize = poolSize,
            ConnectionIdleLifetime = ConnectionIdleLifetimeSeconds,
            ConnectionPruningInterval = ConnectionPruningIntervalSeconds,
        }.ConnectionString;

    // The image runs init scripts on a temporary socket-only server before it accepts TCP; this makes the dependency
    // on the script explicit instead of relying on the container wait strategy.
    private async Task WaitForRolesAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (true)
        {
            try
            {
                await using var connection = new NpgsqlConnection(AppConnectionString);
                await connection.OpenAsync(timeout.Token);
                return;
            }
            catch (NpgsqlException) when (!timeout.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            }
        }
    }
}

/// <summary>Connection strings of a database made by <see cref="PostgresFixture.CreateEmptyDatabaseAsync"/>, one per role.</summary>
public sealed record EmptyDatabase(string Name, string Superuser, string Migrator, string App, string Platform);
