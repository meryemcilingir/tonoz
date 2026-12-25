using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Guests.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Domain.Rates;
using HospitalityOS.Modules.Reservations.Domain.Reservations;
using HospitalityOS.Modules.Reservations.Features.Common;
using HospitalityOS.Modules.Reservations.Infrastructure;
using IPropertySetupApi = HospitalityOS.Modules.PropertySetup.Contracts.IPropertySetupApi;

namespace HospitalityOS.Modules.Reservations.Features.CreateReservation;

/// <summary>
/// Books a reservation (shared by <c>POST /api/reservations</c> and the walk-in of ADR-0016): prices every line (R3, R9),
/// consumes the inventory (R1), creates the confirmed reservation with its snapshots, saves it and publishes
/// <c>reservations.reservation-created</c>. Runs in the caller's unit of work.
/// </summary>
internal sealed class ReservationBooking(
    ReservationsDbContext db,
    IPropertySetupApi setup,
    InventoryConsumption inventory,
    IIntegrationEventPublisher publisher,
    IGuestsApi guests,
    ICurrentUser currentUser,
    IClock clock)
{
    public async Task<Result<(Reservation Reservation, BookingContext Context)>> BookAsync(
        PropertyScope scope,
        DateOnly arrival,
        DateOnly departure,
        ReservationSource source,
        Booker booker,
        string? notes,
        TimeOnly? expectedArrivalTime,
        IReadOnlyList<ReservationLineInput> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(lines);
        var nights = StayPricing.Nights(arrival, departure);
        var context = await BookingContext.LoadAsync(db, setup, scope, arrival, departure, cancellationToken);

        // Price and check every line before touching the inventory (R3, R9).
        var priced = new List<(ReservationLineInput Input, RoomTypeInfo Type, RatePlan Plan, StayPrice Price)>();
        foreach (var line in lines)
        {
            var checkedLine = context.Check(line.RoomTypeId, line.RatePlanId, line.Adults, line.Children);
            if (checkedLine.IsFailure)
            {
                return checkedLine.Error;
            }

            var (type, plan) = checkedLine.Value;
            var price = context.Price(plan, type.Id, nights);
            if (price.IsFailure)
            {
                return price.Error;
            }

            priced.Add((line, type, plan, price.Value));
        }

        // R1: consume the inventory (optimistic concurrency, retried) before the reservation exists.
        var demand = StayPrice.Demand(priced.Select(line => (line.Type.Id, (IEnumerable<DateOnly>)nights)));
        var consumed = await inventory.ConsumeAsync(scope.PropertyId, demand, cancellationToken);
        if (consumed.IsFailure)
        {
            return consumed.Error;
        }

        var now = clock.UtcNow;
        var reservation = Reservation.Create(
            scope.TenantId,
            scope.PropertyId,
            arrival,
            departure,
            source,
            booker,
            notes,
            expectedArrivalTime,
            scope.Settings.Currency,
            currentUser.UserId,
            now,
            reservationId => priced.Select(line => ReservationLine.Create(
                scope.TenantId,
                reservationId,
                line.Type.Id,
                line.Plan,
                context.Policies[line.Plan.CancellationPolicyId],
                line.Input.Adults,
                line.Input.Children,
                line.Price,
                now)));
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync(cancellationToken);

        // ADR-0025: the booker's guest profile is linked in this transaction, so the event already names the guest.
        var guestId = await guests.LinkBookerAsync(
            new BookerDetails(reservation.Id.Value, scope.PropertyId, booker.FirstName, booker.LastName, booker.Email, booker.Phone, booker.Language, booker.VipLevel),
            cancellationToken);
        reservation.LinkGuest(guestId);
        await db.SaveChangesAsync(cancellationToken);

        await publisher.PublishAsync(
            new ReservationCreated(
                reservation.Id.Value,
                reservation.ConfirmationNumber,
                reservation.Arrival,
                reservation.Departure,
                [.. reservation.Lines.Select(line => line.RoomTypeId.Value).Distinct()],
                GuestId: guestId,
                reservation.Source.ToString(),
                reservation.Booker.VipLevel > 0),
            cancellationToken);
        return (reservation, context);
    }
}
