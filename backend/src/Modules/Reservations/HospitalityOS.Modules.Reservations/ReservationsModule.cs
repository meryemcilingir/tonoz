using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.Reservations.Contracts;
using HospitalityOS.Modules.Reservations.Features.Assignments;
using HospitalityOS.Modules.Reservations.Features.CancelReservation;
using HospitalityOS.Modules.Reservations.Features.CheckOut;
using HospitalityOS.Modules.Reservations.Features.CreateReservation;
using HospitalityOS.Modules.Reservations.Features.Inventory;
using HospitalityOS.Modules.Reservations.Features.ListReservations;
using HospitalityOS.Modules.Reservations.Features.ModifyReservation;
using HospitalityOS.Modules.Reservations.Features.Rates;
using HospitalityOS.Modules.Reservations.Features.SearchAvailability;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Reservations;

/// <summary>
/// Composition entry point of the Reservations module (schema `reservations`, docs/03-modules/reservations.md). The only
/// public type of the module project; the host calls it, other modules never do (they use HospitalityOS.Modules.Reservations.Contracts).
/// </summary>
public static class ReservationsModule
{
    /// <summary>Name of the daily job that extends the inventory horizon (task 1.3).</summary>
    public const string InventoryJobName = "reservations.inventory-horizon";

    /// <summary>
    /// Registers the module's handlers, validators, <c>ReservationsDbContext</c> (schema <c>reservations</c>), its outbox
    /// and inbox with the consumers of PropertySetup's events, and the daily inventory job. Requires
    /// <c>AddPersistence()</c>, <c>AddMessaging()</c>, <c>AddPropertyJobs()</c> and the PropertySetup module (<c>IPropertySetupApi</c>).
    /// </summary>
    public static IServiceCollection AddReservationsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IReservationsApi, Api.ReservationsApi>();
        services.AddScoped<InventorySync>();
        services.AddScoped<InventoryConsumption>();
        services.AddScoped<LineCheckOut>();
        services.AddScoped<ReservationBooking>();
        services.AddScoped<RoomAssignments>();
        return services
            .AddModuleDbContext<ReservationsDbContext>(ReservationsDbContext.Schema)
            .AddModuleMessaging(ReservationsDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(ReservationsModule).Assembly)
            .AddPropertyJob<ExtendInventoryHorizon>(InventoryJobName, ReservationsDbContext.Schema, "room_type_inventory")
            .AddRequestHandlers(typeof(ReservationsModule).Assembly);
    }

    /// <summary>
    /// Maps the module's endpoints (REST resources, conventions.md §3), for the property selected in the session:
    /// <c>/api/cancellation-policies</c>, <c>/api/rate-plans</c> with the rate grid <c>/api/rate-plans/{id}/daily-rates</c>,
    /// <c>/api/room-type-inventory</c>, <c>/api/availability</c>, <c>/api/reservations</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapReservationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        CancellationPolicyEndpoints.Map(endpoints.MapGroup("/api/cancellation-policies").WithTags("Cancellation policies"));
        var ratePlans = endpoints.MapGroup("/api/rate-plans").WithTags("Rate plans");
        RatePlanEndpoints.Map(ratePlans);
        DailyRateEndpoints.Map(ratePlans);
        Features.Rates.RateCsvEndpoints.Map(ratePlans);
        GetRoomTypeInventoryEndpoint.Map(endpoints);
        SearchAvailabilityEndpoint.Map(endpoints);

        var reservations = endpoints.MapGroup("/api/reservations").WithTags("Reservations");
        CreateReservationEndpoint.Map(reservations);
        GetReservationEndpoint.Map(reservations);
        ListReservationsEndpoint.Map(reservations);
        Features.RoomConflicts.ListRoomConflictsEndpoint.Map(reservations);
        ModifyReservationEndpoint.Map(reservations);
        CancelReservationEndpoint.Map(reservations);
        RoomAssignmentEndpoints.Map(reservations);
        return endpoints;
    }
}
