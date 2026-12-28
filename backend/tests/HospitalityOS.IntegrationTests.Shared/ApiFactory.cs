using System.Security.Cryptography;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog.Core;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// The real API in process (environment <c>Testing</c>), connected as <c>hos_app</c>, with real JWT bearer
/// authentication: a random signing key per instance; tests get tokens through the Identity endpoints or
/// <see cref="TestTokens"/>, which signs with the same key. Its clock is the run's <see cref="TestClock"/> unless a test
/// replaces <see cref="IClock"/>; token lifetimes are validated against the run's clock.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    // Program assigns Serilog's static bootstrap logger; hosts starting in parallel would freeze each other's logger.
    private static readonly SemaphoreSlim _startLock = new(1, 1);

    private readonly PostgresFixture _database;
    private readonly bool _migrateOnStartup;
    private readonly string? _appConnectionString;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly Action<IWebHostBuilder>? _configureWebHost;
    private readonly IReadOnlyDictionary<string, string>? _settings;
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(JwtOptions.MinimumKeyBytes));

    /// <param name="database">The run's database.</param>
    /// <param name="migrateOnStartup">Only the fixture's shared instance migrates.</param>
    /// <param name="appConnectionString">Overrides the <c>hos_app</c> connection string (e.g. pool size).</param>
    /// <param name="configureServices">Extra test services (handlers, endpoints).</param>
    /// <param name="configureWebHost">Extra host configuration (e.g. a startup filter mapping test endpoints).</param>
    /// <param name="settings">Extra configuration values (e.g. <c>Messaging:Outbox:Enabled</c>).</param>
    public ApiFactory(
        PostgresFixture database,
        bool migrateOnStartup = false,
        string? appConnectionString = null,
        Action<IServiceCollection>? configureServices = null,
        Action<IWebHostBuilder>? configureWebHost = null,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        _settings = settings;
        _database = database;
        _migrateOnStartup = migrateOnStartup;
        _appConnectionString = appConnectionString;
        _configureServices = configureServices;
        _configureWebHost = configureWebHost;
    }

    /// <summary>Builds and starts the host (runs startup migrations when enabled).</summary>
    public async Task StartAsync()
    {
        await _startLock.WaitAsync();
        try
        {
            _ = Services;
        }
        finally
        {
            _startLock.Release();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment("Testing");
        // UseSetting (not ConfigureAppConfiguration): Program reads these while building its services.
        builder.UseSetting($"ConnectionStrings:{ConnectionStringNames.Database}", _appConnectionString ?? _database.AppConnectionString);
        builder.UseSetting($"ConnectionStrings:{ConnectionStringNames.Migrations}", _database.MigratorConnectionString);
        builder.UseSetting(DatabaseMigrator.MigrateOnStartupKey, _migrateOnStartup ? "true" : "false");
        builder.UseSetting($"ConnectionStrings:{ConnectionStringNames.Platform}", _database.PlatformConnectionString);
        builder.UseSetting($"{JwtOptions.SectionName}:SigningKey", _signingKey);

        // Maintenance deletes rows by time and creates partitions; tests run it explicitly (settings can turn it on).
        builder.UseSetting("Maintenance:Enabled", "false");

        // Scheduled property jobs touch every tenant's inventory (xmin changes would make booking tests retry); tests run
        // them explicitly through PropertyJobRunner.
        builder.UseSetting("Scheduling:Enabled", "false");

        // Per-IP limits would trip over the many sign-ins of a test run; the rate-limit tests turn them on.
        builder.UseSetting("RateLimiting:Enabled", "false");

        // E-mail (task 3.8): a capturing sender instead of SMTP (tests read links from it); a failed send is retried once.
        // A placeholder SMTP host, so hosts started as Production pass the start-up check (the sender never connects).
        builder.UseSetting("Email:Host", "smtp.test.invalid");
        builder.UseSetting("Email:Attempts", "2");
        builder.UseSetting("Email:RetryDelay", "00:00:00.050");
        builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IEmailSender, CapturingEmailSender>()));

        // Demo mode on, so the API contract includes the demo endpoints; the T6 tests prove they vanish when it is off.
        builder.UseSetting("Demo:Enabled", "true");
        foreach (var (key, value) in _settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }

        // The server log as a file when the run asks for it (CI uploads it when a test fails).
        if (ServerLogFile.Enabled)
        {
            builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink, ServerLogFile>());
        }

        // The run's fixed clock first, so a test's own clock (configureServices) still replaces it.
        builder.ConfigureTestServices(UseRunClock);
        if (_configureServices is { } configureServices)
        {
            builder.ConfigureTestServices(configureServices);
        }

        _configureWebHost?.Invoke(builder);
    }

    /// <summary>
    /// <see cref="TestClock.Shared"/> as the API's clock, and both JWT schemes validating lifetimes against the run's
    /// clock — where JWT bearer would use the machine's. A host with a fake clock of its own (which jumps to other months
    /// or advances by hours) still accepts tokens issued on the run's clock, as it accepted real-time tokens before.
    /// </summary>
    private static void UseRunClock(IServiceCollection services)
    {
        // Where the Hotel Day Simulator is registered (Demo:Enabled), a simulated demo tenant's flows read its virtual clock
        // over the run's clock, as in the application (ADR-0032).
        services.Replace(ServiceDescriptor.Singleton<IClock>(provider =>
            provider.GetService<ITenantTimeShifts>() is { } shifts ? new TenantAwareClock(TestClock.Shared, shifts) : TestClock.Shared));
        foreach (var scheme in new[] { JwtBearerDefaults.AuthenticationScheme, GuestAuthentication.Scheme })
        {
            services.PostConfigure<JwtBearerOptions>(scheme, bearer =>
            {
                var skew = bearer.TokenValidationParameters.ClockSkew;
                bearer.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, _) =>
                {
                    var now = TestClock.Now.UtcDateTime;
                    return (notBefore is null || notBefore.Value <= now + skew) && expires is { } until && until >= now - skew;
                };
            });
        }
    }
    /// <summary>The e-mails this API "sent" (task 3.8).</summary>
    public CapturingEmailSender Emails => (CapturingEmailSender)Services.GetRequiredService<IEmailSender>();
}
