using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.Modules.Housekeeping.Features.Common;
using HospitalityOS.Modules.Housekeeping.Features.Rooms;
using HospitalityOS.Modules.Housekeeping.Features.Tasks;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Housekeeping;

/// <summary>
/// Composition entry point of the Housekeeping module (schema `housekeeping`, docs/03-modules/housekeeping.md). The only
/// public type of the module project; the host calls it, other modules use HospitalityOS.Modules.Housekeeping.Contracts.
/// </summary>
public static class HousekeepingModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>HousekeepingDbContext</c> (schema <c>housekeeping</c>), its outbox
    /// and inbox with the consumers of FrontDesk's and PropertySetup's events. Requires <c>AddPersistence()</c>,
    /// <c>AddMessaging()</c> and PropertySetup.
    /// </summary>
    public static IServiceCollection AddHousekeepingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<Cleaning>();
        services.AddScoped<HousekeepingDates>();
        services.AddScoped<Contracts.IHousekeepingApi, Api.HousekeepingApi>();
        services.AddScoped<Contracts.IHousekeepingAutomation, Features.Tasks.HousekeepingAutomation>();
        return services
            .AddModuleDbContext<HousekeepingDbContext>(HousekeepingDbContext.Schema)
            .AddModuleMessaging(HousekeepingDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(HousekeepingModule).Assembly)
            .AddRequestHandlers(typeof(HousekeepingModule).Assembly);
    }

    /// <summary>Maps the module's endpoints: <c>/api/housekeeping/rooms</c> and <c>/api/housekeeping/tasks</c>.</summary>
    public static IEndpointRouteBuilder MapHousekeepingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        RoomCleanlinessEndpoints.Map(endpoints.MapGroup("/api/housekeeping/rooms").WithTags("Housekeeping"));
        var tasks = endpoints.MapGroup("/api/housekeeping/tasks").WithTags("Housekeeping");
        CleaningTaskEndpoints.Map(tasks);
        Features.Tasks.CreateCleaningTaskEndpoint.Map(tasks);
        return endpoints;
    }
}
