using System.Net;
using HospitalityOS.BuildingBlocks.Tenancy;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// Loads <c>scripts/seed/dev-seed.sql</c> — the seed of local development and E2E — into the test database as
/// <c>hos_app</c>, exactly as <c>scripts/seed-dev.sh</c> does (psql meta-commands are skipped). Idempotent; loaded once
/// per fixture.
/// </summary>
public static class DevSeed
{
    /// <summary>Tenant "Aurora Hotels".</summary>
    public static readonly TenantId Tenant = new(Guid.Parse("0193c000-0000-7000-8000-000000000001"));

    /// <summary>Aurora Boutique Hotel, the template hotel.</summary>
    public static readonly PropertyId BoutiqueHotel = new(Guid.Parse("0193c000-0000-7000-8000-000000000011"));

    /// <summary>Aurora Bodrum, the second property (settings only).</summary>
    public static readonly PropertyId Bodrum = new(Guid.Parse("0193c000-0000-7000-8000-000000000012"));

    public const string ReceptionistEmail = "reception@aurora.test";
    public const string OwnerEmail = "owner@aurora.test";
    public const string Password = "Aurora-Demo-2026!";

    private const char PsqlMetaCommandPrefix = (char)92; // backslash: \set and friends are psql commands, not SQL

    private static readonly SemaphoreSlim _lock = new(1, 1);
    private static readonly HashSet<PostgresFixture> _loaded = [];

    public static async Task LoadDevSeedAsync(this PostgresFixture database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_loaded.Contains(database))
            {
                return;
            }

            var path = Path.Combine(AppContext.BaseDirectory, "Database", "dev-seed.sql");
            var sql = string.Join('\n', (await File.ReadAllLinesAsync(path, cancellationToken)).Where(line => !line.TrimStart().StartsWith(PsqlMetaCommandPrefix)));

            await using var connection = new NpgsqlConnection(database.AppConnectionString);
            await connection.OpenAsync(cancellationToken);
#pragma warning disable CA2100 // The repository's own seed script.
            await using var command = new NpgsqlCommand(RunClockSql.OnRunClock(sql), connection) { CommandTimeout = 120 };
#pragma warning restore CA2100
            command.BindRunClock(); // the seed's "today" (rates, inventory) is the run's day, not the machine's
            await command.ExecuteNonQueryAsync(cancellationToken);
            _loaded.Add(database);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>A client signed in as a seeded user (password <see cref="Password"/>) with the property selected.</summary>
    public static async Task<HttpClient> SignInSeedUserAsync(this PostgresFixture database, string email, PropertyId property, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var client = database.Api.CreateHttpsClient();
        var login = await client.PostJsonAsync("/api/sessions", new { email, password = Password }, cancellationToken);
        if (login.Status != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Login failed: {login}");
        }

        client.WithBearer(login.Body.GetProperty("accessToken").GetString()!);
        var selected = await client.PostJsonAsync(
            "/api/sessions/current/select-property",
            new { tenantId = Tenant.Value, propertyId = property.Value },
            cancellationToken);
        if (selected.Status != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Property selection failed: {selected}");
        }

        return client.WithBearer(selected.Body.GetProperty("accessToken").GetString()!);
    }
}
