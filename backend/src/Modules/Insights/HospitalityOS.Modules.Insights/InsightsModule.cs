using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.Insights.Features.RoomBoard;
using HospitalityOS.Modules.Insights.Features.Timeline;
using HospitalityOS.Modules.Insights.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Insights;

/// <summary>
/// Composition entry point of the Insights module (schema `insights`, docs/03-modules/insights.md): read models fed by
/// integration events only. The only public type of the module project.
/// </summary>
public static class InsightsModule
{
    /// <summary>Daily deletion of timeline entries older than 90 days (entities.md).</summary>
    public const string TimelineRetentionJobName = "insights.timeline-retention";

    /// <summary>
    /// Registers the module's handlers, <c>InsightsDbContext</c> (schema <c>insights</c>) and its inbox with the
    /// projection consumers. Insights publishes no events (no outbox). Requires <c>AddPersistence()</c>,
    /// <c>AddMessaging()</c>, <c>AddPropertyJobs()</c> and <c>AddRealtime()</c>.
    /// </summary>
    public static IServiceCollection AddInsightsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<Board>();
        services.AddScoped<TimelineRecorder>();
        services.AddScoped<Contracts.IInsightsTimelineHistory, Features.Timeline.TimelineHistory>();
        return services
            .AddModuleDbContext<InsightsDbContext>(InsightsDbContext.Schema)
            .AddModuleMessaging(InsightsDbContext.Schema, hasOutbox: false, consumerAssembly: typeof(InsightsModule).Assembly)
            .AddRequestHandlers(typeof(InsightsModule).Assembly)
            .AddPropertyJob<PruneTimeline>(TimelineRetentionJobName, InsightsDbContext.Schema, "timeline_entries")

            // Never scheduled: the board rebuild, started by the `rebuild-insights` process mode (owner, 2026-12-14). Every
            // property with rooms (PropertySetup's column grant), also those Insights has not heard of.
            .AddManualPropertyJob<RebuildBoard>(RebuildBoard.JobName, "property", "rooms");
    }

    /// <summary>Maps the module's endpoints under <c>/api/insights</c>.</summary>
    public static IEndpointRouteBuilder MapInsightsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var insights = endpoints.MapGroup("/api/insights").WithTags("Insights");
        RoomBoardEndpoints.Map(insights);
        TimelineEndpoints.Map(insights);
        return endpoints;
    }
}
