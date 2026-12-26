using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.TenantIsolationTests.Endpoints;

/// <summary>
/// Task 0.10: the generic cross-tenant suite over <b>every</b> endpoint of the API (T1, T2), run in CI with a report
/// of the endpoint count. Endpoints cannot opt out: the list comes from the API's endpoint data source.
/// </summary>
public sealed class EndpointIsolationTests(PostgresFixture database, EndpointIsolationTests.LeakyApi leaky) : IClassFixture<EndpointIsolationTests.LeakyApi>
{
    public const string ReportFileName = "tenant-isolation-report.md";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task T1_T2_every_endpoint_refuses_tenant_A_access_to_tenant_B()
    {
        var seed = await IsolationSeed.CreateAsync(database, Token);
        seed.DemoSandbox = await FreezeDemoTemplatesAsync();
        var endpoints = database.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();

        var report = await EndpointIsolationSuite.RunAsync(database.Api, database, seed, endpoints, Token);
        await PublishAsync(report);

        Assert.NotEmpty(report.Cases);
        Assert.Equal(endpoints.Sum(endpoint => EndpointIsolationSuite.MethodsOf(endpoint).Count), report.Cases.Count);
        var violations = report.Violations.ToList();
        Assert.True(violations.Count == 0, $"{violations.Count} violation(s):\n{string.Join('\n', violations)}");
        await CheckCommittedSummaryAsync(report);
    }

    /// <summary>
    /// The committed summary (<c>frontend/apps/staff/public/tenant-isolation.json</c>, read by the isolation playground
    /// and the README badge) must match this run; <c>HOS_UPDATE_ISOLATION_REPORT=1</c> rewrites it. CI fails when it is
    /// stale, so the numbers shown are always the ones CI verified.
    /// </summary>
    private static async Task CheckCommittedSummaryAsync(IsolationReport report)
    {
        var path = SummaryPath();
        var generated = report.ToSummaryJson();
        if (Environment.GetEnvironmentVariable("HOS_UPDATE_ISOLATION_REPORT") == "1")
        {
            await File.WriteAllTextAsync(path, generated, Token);
            return;
        }

        var committed = File.Exists(path) ? (await File.ReadAllTextAsync(path, Token)).Replace("\r\n", "\n", StringComparison.Ordinal) : "(missing)";
        Assert.True(
            committed == generated,
            $"{path} is stale. Run HOS_UPDATE_ISOLATION_REPORT=1 dotnet test --project tests/HospitalityOS.TenantIsolationTests and commit it.\nExpected:\n{generated}\nCommitted:\n{committed}");
    }

    private static string SummaryPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend")) && Directory.Exists(Path.Combine(directory.FullName, "backend")))
            {
                return Path.Combine(directory.FullName, "frontend", "apps", "staff", "public", "tenant-isolation.json");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public async Task Suite_reports_leaking_and_writing_endpoints()
    {
        // Rule verification: two deliberately broken endpoints, one echoing B's data and one writing to B past RLS.
        var seed = await IsolationSeed.CreateAsync(database, Token);

        var report = await EndpointIsolationSuite.RunAsync(leaky.Api, database, seed, leaky.Source.Endpoints, Token);
        var violations = report.Violations.ToList();

        Assert.Contains(violations, violation => violation.StartsWith("GET /api/leaky-properties/{propertyId}: response contains tenant B data", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("GET /api/leaky-properties/{propertyId}: B's id in the route answered 200", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("POST /api/leaky-property-renames: B's ids in the body answered 204", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("POST /api/leaky-property-renames: tenant B's data changed", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("GET /api/leaky-widgets/{widgetId}: route parameter 'widgetId' has no resource", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("GET /api/validating-properties/{propertyId}: never reached the tenant check: answered 400 probe.invalid", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("GET /api/silent-properties/{propertyId}: never reached the tenant check: answered 404 without an application error code", StringComparison.Ordinal));
        Assert.DoesNotContain(violations, violation => violation.StartsWith("GET /api/safe-properties/", StringComparison.Ordinal));
    }

    /// <summary>
    /// The demo endpoint (task 2.9) answers 503 without demo templates; frozen from the dev seed's hotels, it really
    /// clones them during the suite (tenant A's session, nothing of B's), so its answer is checked like any other.
    /// </summary>
    private async Task<Guid> FreezeDemoTemplatesAsync()
    {
        await database.LoadDevSeedAsync(Token);
        await using var scope = database.Api.Services.CreateAsyncScope();
        var templates = scope.ServiceProvider.GetRequiredService<HospitalityOS.Modules.Platform.Contracts.IDemoTemplates>();
        await templates.SnapshotAsync("aurora", DevSeed.Tenant, "Europe/Istanbul", Token);
        await templates.SnapshotAsync("harbor", new HospitalityOS.BuildingBlocks.Tenancy.TenantId(Guid.Parse("0193c000-0000-7000-8002-000000000001")), "Europe/London", Token);

        // Someone else's sandbox: A's session holds no demo token for it.
        using var visitor = database.Api.CreateHttpsClient();
        return (await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token)).Body.GetProperty("id").GetGuid();
    }

    private static async Task PublishAsync(IsolationReport report)
    {
        var markdown = report.ToMarkdown();
        TestContext.Current.TestOutputHelper?.WriteLine(markdown);

        // CI publishes this file on the run's summary page (.github/workflows/ci.yml, "Tenant isolation report").
        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, ReportFileName), markdown, Token);
    }

    public sealed record LeakyRename(Guid PropertyId);

    /// <summary>The API with deliberately broken test endpoints (never part of the product).</summary>
    public sealed class LeakyApi(PostgresFixture database) : IAsyncLifetime
    {
        public TestEndpointSource Source { get; private set; } = null!;

        public ApiFactory Api { get; private set; } = null!;

        public ValueTask InitializeAsync()
        {
            Api = new ApiFactory(database, configureServices: services => Source = TestEndpoints.Add(services, endpoints =>
            {
                // Leak: echoes the requested id with 200, without looking anything up in the caller's tenant.
                endpoints.MapGet("/api/leaky-properties/{propertyId}", (Guid propertyId) => Results.Ok(new { propertyId }))
                    .RequirePermission(Permissions.PropertySetup.Manage);

                // Write past RLS: renames any tenant's property with the superuser connection.
                endpoints.MapPost("/api/leaky-property-renames", async (LeakyRename request, CancellationToken cancellationToken) =>
                    {
                        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
                        await connection.OpenAsync(cancellationToken);
                        await connection.ExecuteAsync($"UPDATE platform.properties SET name = 'Renamed by A' WHERE id = '{request.PropertyId}'", null, cancellationToken);
                        return Results.NoContent();
                    })
                    .RequirePermission(Permissions.PropertySetup.Manage);

                // A new resource the seed does not know yet: the suite must refuse to skip it.
                endpoints.MapGet("/api/leaky-widgets/{widgetId}", (Guid widgetId) => Results.NotFound())
                    .RequirePermission(Permissions.PropertySetup.Manage);

                // Correct behaviour for comparison: not found in the caller's tenant, said by the application.
                endpoints.MapGet("/api/safe-properties/{propertyId}", (Guid propertyId) => Results.Problem(statusCode: 404, extensions: new Dictionary<string, object?> { ["code"] = "probe.not_found" }))
                    .RequirePermission(Permissions.PropertySetup.Manage);

                // Stops every request at validation: a 404 would be right, but this one never looks: it must not pass.
                endpoints.MapGet("/api/validating-properties/{propertyId}", (Guid propertyId) => Results.Problem(statusCode: 400, extensions: new Dictionary<string, object?> { ["code"] = "probe.invalid" }))
                    .RequirePermission(Permissions.PropertySetup.Manage);

                // A framework 404 (no application code) is not a refusal by the code that isolates tenants.
                endpoints.MapGet("/api/silent-properties/{propertyId}", (Guid propertyId) => Results.NotFound())
                    .RequirePermission(Permissions.PropertySetup.Manage);
            }));
            return new(Api.StartAsync());
        }

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }
}
