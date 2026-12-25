using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.Modules.FrontDesk.Features.CheckIn;
using HospitalityOS.Modules.FrontDesk.Features.CheckOut;
using HospitalityOS.Modules.FrontDesk.Features.Common;
using HospitalityOS.Modules.FrontDesk.Features.ExtendStay;
using HospitalityOS.Modules.FrontDesk.Features.GuestAccess;
using HospitalityOS.Modules.FrontDesk.Features.MoveRoom;
using HospitalityOS.Modules.FrontDesk.Features.NightAudit;
using HospitalityOS.Modules.FrontDesk.Features.Rooms;
using HospitalityOS.Modules.FrontDesk.Features.Stays;
using HospitalityOS.Modules.FrontDesk.Features.WalkIn;
using HospitalityOS.Modules.FrontDesk.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.FrontDesk;

/// <summary>
/// Composition entry point of the FrontDesk module (schema `frontdesk`, docs/03-modules/front-desk.md). The only public
/// type of the module project; the host calls it, other modules never do (they use HospitalityOS.Modules.FrontDesk.Contracts).
/// </summary>
public static class FrontDeskModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>FrontDeskDbContext</c> (schema <c>frontdesk</c>) and its outbox.
    /// Requires <c>AddPersistence()</c>, <c>AddMessaging()</c> and the Reservations, Billing, Housekeeping, Maintenance and PropertySetup modules.
    /// </summary>
    public static IServiceCollection AddFrontDeskModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<BusinessDates>();
        services.AddScoped<StayOperations>();
        services.AddScoped<NightAuditRunner>();

        // M4/F1: sync queries to Maintenance and Housekeeping; module tests replace the port.
        services.TryAddScoped<IRoomReadiness, ModuleRoomReadiness>();

        // ADR-0022: guest access tokens find their tenant through the platform role's three-column grant; every guest
        // request asks whether its token is still active.
        services.AddTenantLocator(GuestAccessLocator.Table);
        services.AddScoped<IGuestAccessValidator, GuestAccessValidator>();
        // Task 3.3: stay lookups for GuestServices (modules.md §3).
        services.AddScoped<Contracts.IFrontDeskApi, Api.FrontDeskApi>();
        return services
            .AddModuleDbContext<FrontDeskDbContext>(FrontDeskDbContext.Schema)
            .AddModuleMessaging(FrontDeskDbContext.Schema, hasOutbox: true, consumerAssembly: null)
            .AddRequestHandlers(typeof(FrontDeskModule).Assembly);
    }

    /// <summary>Maps the module's endpoints: <c>/api/stays</c> (with guest access), the guest surface <c>/api/guest</c>, <c>/api/business-day</c>, <c>/api/night-audits</c> and <c>DELETE /api/rooms/{id}</c>.</summary>
    public static IEndpointRouteBuilder MapFrontDeskEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var stays = endpoints.MapGroup("/api/stays").WithTags("Stays");
        CheckInGuestEndpoint.Map(stays);
        WalkInGuestEndpoint.Map(stays);
        ExtendStayEndpoint.Map(stays);
        MoveRoomEndpoint.Map(stays);
        CheckOutGuestEndpoint.Map(stays);
        StayEndpoints.Map(endpoints, stays);
        GuestAccessEndpoints.MapStaff(stays);
        GuestAccessEndpoints.MapGuest(endpoints.MapGroup(GuestAuthentication.ApiPathPrefix).WithTags("Guest"));
        NightAuditEndpoints.Map(endpoints.MapGroup("/api/night-audits").WithTags("Night audit"));
        DeactivateRoomEndpoint.Map(endpoints.MapGroup("/api/rooms").WithTags("Rooms")); // ADR-0021: the guarded DELETE of room setup
        return endpoints;
    }
}
