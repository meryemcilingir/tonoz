using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.Maintenance.Features.Common;
using HospitalityOS.Modules.Maintenance.Features.Periods;
using HospitalityOS.Modules.Maintenance.Features.WorkOrders;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Maintenance;

/// <summary>
/// Composition entry point of the Maintenance module (schema `maintenance`, docs/03-modules/maintenance.md). The only
/// public type of the module project; the host calls it, other modules use HospitalityOS.Modules.Maintenance.Contracts.
/// </summary>
public static class MaintenanceModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>MaintenanceDbContext</c> (schema <c>maintenance</c>), its outbox and
    /// inbox. Requires <c>AddPersistence()</c>, <c>AddMessaging()</c> and PropertySetup.
    /// </summary>
    public static IServiceCollection AddMaintenanceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<MaintenanceDates>();
        services.AddScoped<Contracts.IMaintenanceApi, Api.MaintenanceApi>();
        services.AddScoped<Contracts.IMaintenanceOpenWork, Api.MaintenanceOpenWork>();
        services.AddScoped<Contracts.IMaintenanceAutomation, Api.MaintenanceAutomation>();
        return services
            .AddModuleDbContext<MaintenanceDbContext>(MaintenanceDbContext.Schema)
            .AddModuleMessaging(MaintenanceDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(MaintenanceModule).Assembly)
            .AddRequestHandlers(typeof(MaintenanceModule).Assembly)

            // Owner, 2026-12-26: photos of work orders completed twelve months ago are deleted (with the daily jobs).
            .AddPropertyJob<PurgeExpiredWorkOrderPhotos>(PurgeExpiredWorkOrderPhotos.JobName, MaintenanceDbContext.Schema, "work_order_photos");
    }

    /// <summary>Maps the module's endpoints: <c>/api/work-orders</c> and <c>/api/maintenance/periods</c>.</summary>
    public static IEndpointRouteBuilder MapMaintenanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var workOrders = endpoints.MapGroup("/api/work-orders").WithTags("Work orders");
        WorkOrderEndpoints.Map(workOrders);
        WorkOrderPhotoEndpoints.Map(workOrders);
        OperationalPeriodEndpoints.Map(endpoints.MapGroup("/api/maintenance/periods").WithTags("Maintenance"));
        return endpoints;
    }
}
