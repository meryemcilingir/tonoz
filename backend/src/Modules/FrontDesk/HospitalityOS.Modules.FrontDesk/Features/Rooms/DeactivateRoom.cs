using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.FrontDesk.Domain.Stays;
using HospitalityOS.Modules.FrontDesk.Features.Common;
using HospitalityOS.Modules.FrontDesk.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.FrontDesk.Features.Rooms;

/// <summary>
/// Takes a room out of the physical inventory (soft delete), guarded (ADR-0021, owner 2026-12-23): refused while a guest
/// is in the room (<c>frontdesk.room_has_guest</c>) or a room segment holds it tonight or later
/// (<c>frontdesk.room_has_bookings</c>). One transaction: the room row is locked first (<c>FOR UPDATE</c>; every room
/// assignment takes a shared lock on it), then both checks run, then PropertySetup deactivates it and publishes
/// <c>property.room-changed</c>. Housekeeping cancels the room's open tasks from that event; maintenance work orders stay.
/// An inactive room answers 204 again without checks.
/// </summary>
internal sealed record DeactivateRoom(RoomId Id) : ICommand<Result>;

internal sealed class DeactivateRoomHandler(
    FrontDeskDbContext db,
    ITenantContext tenant,
    BusinessDates businessDates,
    IPropertySetupApi setup,
    IReservationsApi reservations)
    : ICommandHandler<DeactivateRoom, Result>
{
    public async Task<Result> HandleAsync(DeactivateRoom request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var room = await setup.LockRoomAsync(propertyId, request.Id, exclusive: true, cancellationToken);
        if (room is null)
        {
            return FrontDeskErrors.RoomNotFound;
        }

        if (!room.IsActive)
        {
            return Result.Success();
        }

        if (await db.Stays.AnyAsync(stay => stay.PropertyId == propertyId && stay.Status == StayStatus.InHouse && stay.CurrentRoomId == request.Id, cancellationToken))
        {
            return FrontDeskErrors.RoomHasGuest;
        }

        // Without settings there is no business date yet, and nothing can have been booked into the room.
        var today = (await businessDates.PeekAsync(propertyId, cancellationToken))?.Date ?? DateOnly.MinValue;
        if (await reservations.IsRoomAssignedFromAsync(request.Id, today, cancellationToken))
        {
            return FrontDeskErrors.RoomHasBookings;
        }

        return await setup.DeactivateRoomAsync(propertyId, request.Id, cancellationToken);
    }
}

internal static class DeactivateRoomEndpoint
{
    /// <summary>
    /// <c>DELETE /api/rooms/{id}</c> (property.setup.manage — the room setup permission, unchanged by the move to
    /// FrontDesk): 204; 404; 409 with a guest in the room or booked into it.
    /// </summary>
    public static void Map(IEndpointRouteBuilder rooms) =>
        rooms.MapDelete(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new DeactivateRoom(new RoomId(id)), cancellationToken)).ToHttpResult())
            .WithName("DeactivateRoom")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.PropertySetup.Manage);
}
