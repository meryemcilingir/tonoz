using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.Modules.Platform.Contracts;
using HospitalityOS.Modules.Platform.Features.DemoSandboxes;
using HospitalityOS.Modules.Platform.Features.OutboxMessages;
using HospitalityOS.Modules.Platform.Features.PropertyRegistry;
using HospitalityOS.Modules.Platform.Features.TenantDirectory;
using HospitalityOS.Modules.Platform.Infrastructure;
using HospitalityOS.Modules.Platform.Infrastructure.Cloning;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Platform;

/// <summary>
/// Composition entry point of the Platform module (schema `platform`, docs/03-modules/platform.md). The only public type of the
/// module project; the host calls it, other modules never do (they use HospitalityOS.Modules.Platform.Contracts).
/// </summary>
public static class PlatformModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>PlatformDbContext</c> (schema <c>platform</c>) and the
    /// <c>IPropertyRegistry</c> and <c>ITenantDirectory</c> contracts. Requires
    /// <c>AddPersistence()</c>. Consumers follow in later tasks.
    /// </summary>
    public static IServiceCollection AddPlatformModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IPropertyRegistry, PropertyRegistry>();
        services.AddScoped<ITenantDirectory, TenantDirectory>();
        services.AddScoped<IFeatureFlags, Features.FeatureFlags.FeatureFlags>();

        // Demo sandboxes (task 2.9, ADR-0006, ADR-0018): endpoints and clean-up only when Demo:Enabled (T6).
        services.AddOptions<DemoOptions>().BindConfiguration(DemoOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<TenantCloner>();
        services.AddScoped<DemoSandboxes>();
        services.AddScoped<IDemoSandboxAccess, DemoSandboxAccess>();
        services.AddScoped<RlsDiagnostic>();
        services.AddScoped<DemoTemplates>();
        services.AddScoped<IDemoTemplates>(provider => provider.GetRequiredService<DemoTemplates>());
        services.AddHostedService<DemoSandboxCleanupService>();
        return services
            .AddModuleDbContext<PlatformDbContext>(PlatformDbContext.Schema)
            .AddRequestHandlers(typeof(PlatformModule).Assembly);
    }

    /// <summary>
    /// Maps the module's endpoints. Routes are REST resources (<c>/api/rooms</c>), not module prefixes
    /// (conventions.md §3); every endpoint declares a permission. Today: the failed outbox messages (task 0.8).
    /// </summary>
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        OutboxMessageEndpoints.Map(endpoints);
        DemoSandboxEndpoints.Map(endpoints);
        Features.FeatureFlags.FeatureFlagEndpoints.Map(endpoints);
        return endpoints;
    }
}
