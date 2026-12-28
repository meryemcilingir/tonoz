using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.Modules.Automation.Engine;
using HospitalityOS.Modules.Automation.Features;
using HospitalityOS.Modules.Automation.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Automation;

/// <summary>
/// Composition entry point of the Automation module (schema <c>automation</c>, docs/03-modules/automation.md, ADR-0035):
/// the rule DSL (5.1), rules with versions, the execution engine and its executions (5.2). The only public type of the
/// module project.
/// </summary>
public static class AutomationModule
{
    /// <summary>
    /// Registers <c>AutomationDbContext</c>, its outbox (<c>automation.rule-executed</c>, <c>automation.loop-prevented</c>) and
    /// inbox (the trigger consumer), the engine and the handlers. Requires the GuestServices, Housekeeping, Maintenance,
    /// Notifications, Identity, FrontDesk and PropertySetup modules.
    /// </summary>
    public static IServiceCollection AddAutomationModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<Enrichment>();
        services.AddScoped<ScopeRunner>();
        services.AddScoped<ActionRunner>();
        services.AddScoped<AutomationEngine>();
        return services
            .AddModuleDbContext<AutomationDbContext>(AutomationDbContext.Schema)
            .AddModuleMessaging(AutomationDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(AutomationModule).Assembly)
            .AddRequestHandlers(typeof(AutomationModule).Assembly);
    }

    /// <summary>Maps <c>/api/automations</c>.</summary>
    public static IEndpointRouteBuilder MapAutomationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        AutomationEndpoints.Map(endpoints);
        return endpoints;
    }
}
