using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Storage;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HospitalityOS.Api.Health;

/// <summary>
/// Infrastructure probes, not business endpoints: anonymous by design, no tenant context,
/// excluded from the permission requirement and the tenant isolation suite.
/// </summary>
internal static class HealthEndpoints
{
    public const string ReadyTag = "ready";

    private const string InfrastructureProbe = "Infrastructure probe: status only, no tenant data (security-and-authorization.md §6).";

    /// <summary>Readiness uses the application-role <c>NpgsqlDataSource</c> registered by <c>AddPersistence()</c>.</summary>
    public static IServiceCollection AddHealthProbes(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", HealthStatus.Unhealthy, [ReadyTag], TimeSpan.FromSeconds(3))
            .AddOutboxHealthCheck(ReadyTag)
            .AddFileStorageHealthCheck(ReadyTag);

        return services;
    }

    public static IEndpointRouteBuilder MapHealthProbes(this IEndpointRouteBuilder endpoints)
    {
        // Liveness: the process answers HTTP. No dependency checks, so a database outage never restarts the API.
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymousWithoutPermission(InfrastructureProbe);

        // Readiness: dependencies needed to serve traffic (database) plus outbox delivery (Degraded, still 200).
        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) })
            .AllowAnonymousWithoutPermission(InfrastructureProbe);

        return endpoints;
    }
}
