// Composition root. The middleware order below follows docs/01-architecture/architecture-overview.md §4. Modules are registered in dependency order
// (docs/01-architecture/modules.md §3).
using HospitalityOS.Api.Health;
using HospitalityOS.Api.Hosting;
using HospitalityOS.Api.Observability;
using HospitalityOS.Api.OpenApi;
using HospitalityOS.Api.Realtime;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Maintenance;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Storage;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Automation;
using HospitalityOS.Modules.Billing;
using HospitalityOS.Modules.Concierge;
using HospitalityOS.Modules.Dining;
using HospitalityOS.Modules.FrontDesk;
using HospitalityOS.Modules.Guests;
using HospitalityOS.Modules.GuestServices;
using HospitalityOS.Modules.Housekeeping;
using HospitalityOS.Modules.Identity;
using HospitalityOS.Modules.Insights;
using HospitalityOS.Modules.Maintenance;
using HospitalityOS.Modules.Notifications;
using HospitalityOS.Modules.Platform;
using HospitalityOS.Modules.PropertySetup;
using HospitalityOS.Modules.Reservations;
using HospitalityOS.Simulation;
using HospitalityOS.Simulation.DaySimulator;
using Serilog;

SerilogSetup.CreateBootstrapLogger();

try
{
    // Process modes: `seed-demo` (Development only: virtual clock, loopback, plays the demo template, exits) and `migrate`
    // (one-shot: applies pending migrations as hos_migrator, exits; runs before the API in production) and `seed-templates`
    // (Demo only, one-shot: loads the frozen demo templates from the mounted snapshot, after migrate, before the API).
    // `rebuild-open-items` (one-shot, after migrate: the shift handover's open items from the owning modules' state).
    // `rebuild-insights` (one-shot, by hand: the Live Room Board from the owning modules' state, owner 2026-12-14).
    var builder = WebApplication.CreateBuilder(
        RebuildInsightsMode.NormalizeArguments(
            RebuildOpenItemsMode.NormalizeArguments(SeedTemplatesMode.NormalizeArguments(MigrateMode.NormalizeArguments(SeedDemoMode.NormalizeArguments(args))))));
    var migrateOnly = MigrateMode.Configure(builder);
    var rebuildOpenItemsOnly = RebuildOpenItemsMode.Configure(builder);
    var rebuildInsightsOnly = RebuildInsightsMode.Configure(builder);
    var seedTemplatesOnly = SeedTemplatesMode.Configure(builder);

    builder.AddSerilogLogging();
    builder.AddObservability();
    builder.Services.AddHospitalityProblemDetails();
    builder.Services.AddSingleton<IClock, SystemClock>();
    builder.Services.AddDispatcher();
    // Application role (hos_app), unit of work, tenant context, transaction behaviours (ADR-0012). After AddDispatcher.
    builder.Services.AddPersistence(builder.Configuration);
    // Outbox/inbox (ADR-0003): publisher, processor (role hos_platform reads, hos_app handles), consumers per module.
    builder.Services.AddMessaging(builder.Configuration);
    // Scheduled maintenance as hos_platform (task 0.11b, ADR-0014): audit partitions ahead, expired idempotency
    // records, processed outbox rows.
    builder.Services.AddMaintenance(builder.Configuration);
    // Scheduled per-property commands (task 1.3): hos_platform lists (tenant, property) pairs, each command runs as
    // hos_app in that tenant (T4). Today: the daily inventory horizon of Reservations.
    builder.Services.AddPropertyJobs(builder.Configuration);
    builder.Services.AddHealthProbes();
    // Staff access tokens (JWT, issued by Identity); fails at startup without a signing key of at least 256 bits.
    builder.Services.AddJwtAuthentication(builder.Configuration);
    // Guest links and QR codes (ADR-0022): the guest app's base URL (GuestApp:BaseUrl) and QRCoder's SVG output (Q18).
    builder.Services.AddGuestLinks(builder.Configuration);
    // Invitations and password resets (task 3.8, Q11, ADR-0024): staff links (StaffApp:BaseUrl) and the bounded mail
    // queue with MailKit; Production refuses to start without Email:Host.
    builder.Services.AddStaffLinks(builder.Configuration);
    builder.Services.AddEmail(builder.Configuration, builder.Environment);
    // Work order photos (task 3.10, Q13): files on the volume under the tenant's prefix, signed URLs, SkiaSharp re-encoding.
    builder.Services.AddFileStorage(builder.Configuration);
    // Fallback policy: authenticated (else 401) with a tenant context (else 403 tenant.context_missing); endpoints
    // declare a permission (403 auth.permission_denied) or an explicit exemption.
    builder.Services.AddHospitalityAuthorization();
    // Per-IP limits of login, refresh and new demo sandboxes (task 2.9) and the client IP behind the configured proxy.
    builder.Services.AddHospitalityRateLimiting(builder.Configuration);
    // SignalR OperationsHub and IRealtimeNotifier (task 0.11): groups from server-side claims only (T3).
    builder.Services.AddRealtime();
    // OpenAPI document: the contract the frontend client is generated from (task 0.12a, Q5).
    builder.Services.AddApiContract(builder.Configuration);

    builder.Services
        .AddPlatformModule()
        .AddIdentityModule()
        .AddPropertySetupModule()
        .AddReservationsModule()
        .AddBillingModule()
        .AddHousekeepingModule()
        .AddMaintenanceModule()
        .AddFrontDeskModule()
        .AddInsightsModule()
        .AddNotificationsModule()
        .AddGuestsModule()
        .AddGuestServicesModule()
        .AddDiningModule()
        .AddConciergeModule(builder.Configuration)
        .AddAutomationModule();

    // After the modules: replaces the clock. Throws outside Development, so a production process never runs on virtual time.
    var seedDemo = SeedDemoMode.Configure(builder);
    // The Hotel Day Simulator (task 3.11, ADR-0032): per-tenant virtual clocks and scenario runs where demo sandboxes
    // exist (Development, Testing, Demo); never in Production or a process mode. After every other IClock registration.
    builder.Services.AddHotelDaySimulator(builder.Configuration, builder.Environment);
    // Production / Demo / Development: demo features only where they belong, Demo only within the sandbox limits.
    DemoEnvironment.Verify(builder);

    var app = builder.Build();

    if (migrateOnly)
    {
        return await MigrateMode.RunAsync(app);
    }

    if (seedTemplatesOnly)
    {
        return await SeedTemplatesMode.RunAsync(app);
    }

    if (rebuildOpenItemsOnly)
    {
        return await RebuildOpenItemsMode.RunAsync(app);
    }

    if (rebuildInsightsOnly)
    {
        return await RebuildInsightsMode.RunAsync(app);
    }

    // Development and tests only (Database:MigrateOnStartup), with the migration role hos_migrator.
    await app.MigrateDatabaseIfConfiguredAsync();

    // The client's address from the trusted proxy (ForwardedHeaders:KnownProxies/KnownNetworks), before anything reads it.
    app.UseHospitalityForwardedHeaders();
    // Correlation is outermost so the request summary and every log below carry CorrelationId.
    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseRequestLogging();
    // Unhandled exceptions → logged once, answered with a 500 ProblemDetails (code server.unexpected_error, traceId).
    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseAuthentication();
    // Tenant from the tid/pid claims; missing → empty context → refused by the fallback policy below.
    app.UseTenantContext();
    // A simulated demo hotel's responses carry its virtual time (X-Hotel-Time) for the apps' countdowns.
    app.UseHotelTimeHeader();
    app.UseAuthorization();
    // Named per-IP policies on the anonymous endpoints (login, refresh, demo sandboxes); 429 with Retry-After.
    app.UseRateLimiter();
    // Idempotency-Key header → scoped key for IIdempotentCommand (rule E5); malformed → 400.
    app.UseIdempotencyKey();

    app.MapHealthProbes();
    app.MapPlatformEndpoints();
    app.MapHotelDaySimulator();
    app.MapIdentityEndpoints();
    app.MapPropertySetupEndpoints();
    app.MapReservationsEndpoints();
    app.MapFrontDeskEndpoints();
    app.MapBillingEndpoints();
    app.MapHousekeepingEndpoints();
    app.MapMaintenanceEndpoints();
    app.MapInsightsEndpoints();
    app.MapNotificationsEndpoints();
    app.MapGuestsEndpoints();
    app.MapGuestServicesEndpoints();
    app.MapDiningEndpoints();
    app.MapConciergeEndpoints();
    app.MapAutomationEndpoints();
    app.MapRealtimeHubs();
    app.MapApiContract(app.Configuration);
    app.MapDeploymentEndpoints();
    app.MapFileEndpoints();

    // Every endpoint declares exactly one permission or an explicit exemption; otherwise the API does not start.
    app.VerifyEndpointPermissions();

    if (seedDemo)
    {
        return await SeedDemoMode.RunAsync(app);
    }

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    Log.Fatal(exception, "API terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}
