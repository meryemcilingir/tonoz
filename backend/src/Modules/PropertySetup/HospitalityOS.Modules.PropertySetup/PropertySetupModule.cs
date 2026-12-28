using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.Modules.PropertySetup.Api;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.PropertySetup.Features.Floors;
using HospitalityOS.Modules.PropertySetup.Features.Rooms;
using HospitalityOS.Modules.PropertySetup.Features.RoomTypes;
using HospitalityOS.Modules.PropertySetup.Features.Settings;
using HospitalityOS.Modules.PropertySetup.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.PropertySetup;

/// <summary>
/// Composition entry point of the PropertySetup module (schema `property`, docs/03-modules/property-setup.md). The only public type of the
/// module project; the host calls it, other modules never do (they use HospitalityOS.Modules.PropertySetup.Contracts).
/// </summary>
public static class PropertySetupModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>PropertySetupDbContext</c> (schema <c>property</c>), its outbox and
    /// the <c>IPropertySetupApi</c> contract. Requires <c>AddPersistence()</c> and <c>AddMessaging()</c>.
    /// </summary>
    public static IServiceCollection AddPropertySetupModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IPropertySetupApi, PropertySetupApi>();

        // ADR-0022: a scanned static room code finds its tenant through the platform role's three-column grant.
        services.AddTenantLocator(RoomQrCodeLocator.Table);
        services.AddScoped<IRoomQrCodeLocator, RoomQrCodeLocator>();
        return services
            .AddModuleDbContext<PropertySetupDbContext>(PropertySetupDbContext.Schema)
            .AddModuleMessaging(PropertySetupDbContext.Schema, hasOutbox: true, consumerAssembly: null)
            .AddRequestHandlers(typeof(PropertySetupModule).Assembly);
    }

    /// <summary>
    /// Maps the module's endpoints (REST resources, conventions.md §3), all under <c>property.setup.manage</c> and for
    /// the property selected in the session: <c>/api/property-settings</c>, <c>/api/floors</c>, <c>/api/room-types</c>,
    /// <c>/api/rooms</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapPropertySetupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var settings = endpoints.MapGroup("/api/property-settings").WithTags("Property settings");
        GetPropertySettingsEndpoint.Map(settings);
        ConfigurePropertySettingsEndpoint.Map(settings);

        FloorEndpoints.Map(endpoints.MapGroup("/api/floors").WithTags("Floors"));
        RoomTypeEndpoints.Map(endpoints.MapGroup("/api/room-types").WithTags("Room types"));
        var rooms = endpoints.MapGroup("/api/rooms").WithTags("Rooms");
        RoomEndpoints.Map(rooms);
        RotateRoomQrCodeEndpoint.Map(rooms);
        RoomCsvEndpoints.Map(rooms);
        return endpoints;
    }
}
