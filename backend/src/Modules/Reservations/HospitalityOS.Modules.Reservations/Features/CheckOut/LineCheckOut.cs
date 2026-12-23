using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Reservations.Contracts;
using HospitalityOS.Modules.Reservations.Domain.Rates;
using HospitalityOS.Modules.Reservations.Features.Assignments;
using HospitalityOS.Modules.Reservations.Features.Common;
using HospitalityOS.Modules.Reservations.Features.CreateReservation;
using HospitalityOS.Modules.Reservations.Infrastructure;

namespace HospitalityOS.Modules.Reservations.Features.CheckOut;

/// <summary>
/// The Reservations part of a check-out (ADR-0016 as amended by ADR-0020): the line departs on FrontDesk's business
/// date, its room segment ends there (the room can be assigned again tonight, R6), an early departure releases the
/// inventory of the remaining nights (F7, they can be sold again at once), and the reservation is checked out when every
/// line has. Runs in the caller's unit of work. Idempotent: a line that already departed is left as it is.
/// </summary>
internal sealed class LineCheckOut(ReservationsDbContext db, InventoryConsumption inventory, RoomAssignments assignments, IClock clock)
{
    public async Task<Result> CheckOutAsync(PropertyId propertyId, ReservationId reservationId, Guid lineId, DateOnly businessDate, CancellationToken cancellationToken)
    {
        var reservation = await ReservationLoader.LoadAsync(db, reservationId, propertyId, cancellationToken);
        if (reservation?.Line(lineId) is not { } line)
        {
            return reservation is null ? ReservationsErrors.ReservationNotFound : ReservationsErrors.LineNotFound;
        }

        if (line.DepartedOn is not null)
        {
            return Result.Success();
        }

        if (businessDate < reservation.Departure)
        {
            // A release never fails a business rule; only contention that outlasts the retries can stop it.
            var remaining = StayPricing.Nights(businessDate, reservation.Departure);
            var release = StayPrice.Demand([(line.RoomTypeId, remaining)]).ToDictionary(pair => pair.Key, pair => -pair.Value);
            var released = await inventory.ApplyAsync(propertyId, release, cancellationToken);
            if (released.IsFailure)
            {
                return ReservationsErrors.InventoryBusy;
            }
        }

        foreach (var segment in (await assignments.ActiveOfAsync(reservation, cancellationToken)).Where(segment => segment.LineId == line.Id))
        {
            segment.EndOn(businessDate < segment.To ? businessDate : segment.To);
        }

        reservation.CheckOutLine(line.Id, businessDate, clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
