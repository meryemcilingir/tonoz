using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.Notifications.Features;
using HospitalityOS.Modules.Notifications.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Notifications;

/// <summary>
/// Composition entry point of the Notifications module (schema `notifications`, docs/03-modules/notifications.md):
/// in-app notifications built from other modules' events (task 2.7). The only public type of the module project.
/// </summary>
public static class NotificationsModule
{
    /// <summary>
    /// Registers the module's handlers, <c>NotificationsDbContext</c> (schema <c>notifications</c>) and its inbox with the
    /// consumers. No outbox in v0.1. Requires <c>AddPersistence()</c>, <c>AddMessaging()</c>, <c>AddRealtime()</c>,
    /// Identity and PropertySetup.
    /// </summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<Notifier>();
        services.AddScoped<Contracts.INotificationsAutomation, Features.NotificationsAutomation>();
        services.AddScoped<Consumers.OpenItems>();
        return services
            .AddModuleDbContext<NotificationsDbContext>(NotificationsDbContext.Schema)
            .AddModuleMessaging(NotificationsDbContext.Schema, hasOutbox: false, consumerAssembly: typeof(NotificationsModule).Assembly)
            .AddRequestHandlers(typeof(NotificationsModule).Assembly)

            // Task 3.9: notifications (and finished open items) older than 90 days go, with the daily jobs.
            .AddPropertyJob<PruneNotifications>(PruneNotifications.JobName, NotificationsDbContext.Schema, "notifications")

            // Never scheduled: the open-items rebuild, started by the `rebuild-open-items` process mode (deployment.md). Every
            // property with rooms (PropertySetup's column grant), not only those Notifications has heard of.
            .AddManualPropertyJob<RebuildOpenItems>(RebuildOpenItems.JobName, "property", "rooms");
    }

    /// <summary>Maps <c>/api/notifications</c> and <c>/api/handovers</c> (task 3.9).</summary>
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        NotificationEndpoints.Map(endpoints.MapGroup("/api/notifications").WithTags("Notifications"));
        HandoverEndpoints.Map(endpoints.MapGroup("/api/handovers").WithTags("Handovers"));
        return endpoints;
    }
}
