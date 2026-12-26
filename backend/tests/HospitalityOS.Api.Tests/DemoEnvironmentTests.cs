using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Simulation.DaySimulator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Api.Tests;

/// <summary>
/// Production, Demo and the rest (deployment.md, DemoEnvironment): demo features never run in Production; the Demo
/// environment always has them, and only within the sandbox limits of ADR-0006 (3 h, 50 sandboxes, 3 per IP and hour).
/// The virtual clock is refused in Demo by SeedDemoModeGuardTests.
/// </summary>
public sealed class DemoEnvironmentTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Demo_features_outside_development_testing_and_demo_do_not_start(string environment)
    {
        await using var api = Api(environment, new() { ["Demo:Enabled"] = "true" });

        var exception = await Assert.ThrowsAnyAsync<Exception>(api.StartAsync);

        Assert.Contains("Demo features (Demo:Enabled) run only in", Flatten(exception), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Production_has_no_demo_endpoints_and_tells_the_ui_it_is_not_a_demo()
    {
        await using var api = Api("Production", new() { ["Demo:Enabled"] = "false" });
        await api.StartAsync();
        using var client = api.CreateClient();

        Assert.False(await DeploymentIsDemoAsync(client));
        // Not mapped at all (an unknown route answers 401 through the fallback policy, so the route table is the proof).
        var routes = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty);
        Assert.DoesNotContain(routes, route => route.StartsWith("/api/demo", StringComparison.Ordinal));

        // The Hotel Day Simulator (task 3.11, ADR-0032) is not part of a Production host: no per-tenant clock, no runs, and
        // the application's clock is never tenant-aware — no tenant's time can ever be shifted.
        Assert.Null(api.Services.GetService<DemoClocks>());
        Assert.Null(api.Services.GetService<ITenantTimeShifts>());
        Assert.Null(api.Services.GetService<ScenarioRuns>());
        Assert.IsNotType<TenantAwareClock>(api.Services.GetRequiredService<IClock>());
        Assert.DoesNotContain(routes, route => route.Contains("simulation", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Production_never_registers_the_simulator_even_when_asked_to()
    {
        // Demo:Enabled in Production does not start at all (above); the simulator's own guard holds even without that check.
        var services = new ServiceCollection();
        services.AddSingleton<IClock, SystemClock>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Demo:Enabled"] = "true" }).Build();
        var production = new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = "Production" };

        Assert.False(services.AddHotelDaySimulator(configuration, production));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(ITenantTimeShifts));
        await using var provider = services.BuildServiceProvider();
        Assert.IsType<SystemClock>(provider.GetRequiredService<IClock>());
    }

    [Fact]
    public async Task Demo_environment_turns_on_the_demo_with_its_limits_and_tells_the_ui()
    {
        // Only what appsettings.Demo.json says: the factory's test defaults (Demo on, rate limiting off) are undone.
        await using var api = Api("Demo", new() { ["Demo:Enabled"] = "true", ["RateLimiting:Enabled"] = "true" });
        await api.StartAsync();
        using var client = api.CreateClient();

        Assert.True(await DeploymentIsDemoAsync(client));
        var configuration = api.Services.GetRequiredService<IConfiguration>();
        Assert.Equal(TimeSpan.FromHours(3), configuration.GetValue<TimeSpan>("Demo:SandboxLifetime"));
        Assert.Equal(50, configuration.GetValue<int>("Demo:MaxActiveSandboxes"));
        Assert.Equal(3, configuration.GetValue<int>("RateLimiting:DemoSandboxesPerHour"));

        // The endpoint exists (no templates in this database: 503, not 404).
        using var sandbox = await client.PostAsJsonAsync(new Uri("/api/demo/sandboxes", UriKind.Relative), new { }, Token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, sandbox.StatusCode);

        // The simulator exists here (task 3.11): sandboxes' tenants may get a virtual clock.
        Assert.NotNull(api.Services.GetService<ScenarioRuns>());
    }

    [Theory]
    [InlineData("Demo:Enabled", "false", "Demo:Enabled must be true")]
    [InlineData("Demo:SandboxLifetime", "04:00:00", "Demo:SandboxLifetime must be at most")]
    [InlineData("Demo:MaxActiveSandboxes", "51", "Demo:MaxActiveSandboxes must be")]
    [InlineData("RateLimiting:Enabled", "false", "RateLimiting:Enabled must be true")]
    [InlineData("RateLimiting:DemoSandboxesPerHour", "10", "RateLimiting:DemoSandboxesPerHour must be")]
    [InlineData("Ai:Provider", "Gemini", "Ai:Provider must be Simulated")]
    public async Task Demo_environment_without_the_sandbox_limits_does_not_start(string key, string value, string expected)
    {
        var settings = new Dictionary<string, string> { ["Demo:Enabled"] = "true", ["RateLimiting:Enabled"] = "true", [key] = value };
        await using var api = Api("Demo", settings);

        var exception = await Assert.ThrowsAnyAsync<Exception>(api.StartAsync);

        Assert.Contains(expected, Flatten(exception), StringComparison.Ordinal);
    }

    /// <summary>The API in <paramref name="environment"/>; the host loads appsettings.{environment}.json itself.</summary>
    private ApiFactory Api(string environment, Dictionary<string, string> settings) =>
        new(database, configureWebHost: builder => builder.UseEnvironment(environment), settings: settings);

    private static async Task<bool> DeploymentIsDemoAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/api/deployment", UriKind.Relative), Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        return body.RootElement.GetProperty("demo").GetBoolean();
    }

    private static string Flatten(Exception exception)
    {
        var messages = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        return string.Join(" | ", messages);
    }
}
