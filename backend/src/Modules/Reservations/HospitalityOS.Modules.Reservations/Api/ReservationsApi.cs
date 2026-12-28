using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Domain.Assignments;
using HospitalityOS.Modules.Reservations.Domain.Rates;
using HospitalityOS.Modules.Reservations.Domain.Reservations;
using HospitalityOS.Modules.Reservations.Features.Assignments;
using HospitalityOS.Modules.Reservations.Features.CancelReservation;
using HospitalityOS.Modules.Reservations.Features.CheckOut;
using HospitalityOS.Modules.Reservations.Features.Common;
using HospitalityOS.Modules.Reservations.Features.CreateReservation;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Reservations.Api;

/// <summary>
/// <see cref="IReservationsApi"/>: runs in the caller's unit of work (the module DbContexts share the scope's connection and
/// transaction), so FrontDesk's atomic stay operations (ADR-0016) commit or roll back as one.
/// </summary>
internal sealed class ReservationsApi(
    ReservationsDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    ReservationBooking booking,
    InventoryConsumption inventory,
    RoomAssignments assignments,
    IIntegrationEventPublisher publisher,
    LineCheckOut lineCheckOut,
    IClock clock) : IReservationsApi
{
    public async Task<IReadOnlyList<ArrivalSegmentInfo>> ListArrivalSegmentsAsync(DateOnly from, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return [];
        }

        return await db.Assignments.AsNoTracking()
            .Where(assignment => assignment.PropertyId == propertyId && assignment.Status == AssignmentStatus.Active && assignment.To > from)
            .Join(
                db.Reservations.AsNoTracking().Where(reservation => reservation.Status == ReservationStatus.Confirmed),
                assignment => assignment.ReservationId,
                reservation => reservation.Id,
                (assignment, reservation) => new ArrivalSegmentInfo(
                    assignment.ReservationId.Value, assignment.LineId, assignment.RoomId.Value, assignment.From, assignment.To, reservation.ExpectedArrivalTime))
            .ToListAsync(cancellationToken);
    }

    public async Task<ArrivalInfo?> GetArrivalAsync(ReservationId reservationId, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return null;
        }

        var reservation = await db.Reservations.AsNoTracking().Include(candidate => candidate.Lines)
            .SingleOrDefaultAsync(candidate => candidate.Id == reservationId && candidate.PropertyId == propertyId, cancellationToken);
        if (reservation is null)
        {
            return null;
        }

        var lines = new List<ArrivalLineInfo>();
        foreach (var line in reservation.Lines.OrderBy(line => line.Id))
        {
            lines.Add(new ArrivalLineInfo(line.Id, (await ActiveSegmentOnAsync(line.Id, reservation.Arrival, cancellationToken))?.RoomId));
        }

        return new ArrivalInfo(reservation.Id, reservation.Status.ToString(), reservation.Arrival, lines);
    }

    public async Task<ReservationLineInfo?> GetLineAsync(ReservationId reservationId, Guid lineId, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return null;
        }

        var reservation = await db.Reservations.AsNoTracking().Include(candidate => candidate.Lines)
            .SingleOrDefaultAsync(candidate => candidate.Id == reservationId && candidate.PropertyId == propertyId, cancellationToken);
        if (reservation?.Line(lineId) is not { } line)
        {
            return null;
        }

        var room = await ActiveSegmentOnAsync(lineId, reservation.Arrival, cancellationToken);
        return new ReservationLineInfo(
            reservation.Id, line.Id, reservation.ConfirmationNumber, reservation.Status.ToString(), reservation.Arrival, reservation.Departure,
            line.RoomTypeId, room?.RoomId, reservation.Booker.VipLevel > 0);
    }

    public async Task<Result<CheckInInfo>> CheckInAsync(ReservationId reservationId, Guid lineId, DateOnly businessDate, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var reservation = await ReservationLoader.LoadAsync(db, reservationId, propertyId, cancellationToken);
        if (reservation is null)
        {
            return ReservationsErrors.ReservationNotFound;
        }

        if (reservation.Line(lineId) is null)
        {
            return ReservationsErrors.LineNotFound;
        }

        if (reservation.Status is not (ReservationStatus.Confirmed or ReservationStatus.InHouse))
        {
            return ReservationsErrors.NotConfirmed;
        }

        // F1: arrival = business date. An earlier arrival not yet audited is still on that business date (late arrival);
        // after night audit it is a no-show.
        if (reservation.Arrival != businessDate)
        {
            return ReservationsErrors.ArrivalNotToday;
        }

        var segment = await ActiveSegmentOnAsync(lineId, businessDate, cancellationToken);
        if (segment is null)
        {
            return ReservationsErrors.NoRoomAssigned;
        }

        reservation.CheckIn(clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return new CheckInInfo(segment.RoomId, reservation.Arrival, reservation.Departure, reservation.Booker.VipLevel > 0);
    }

    public async Task<Result<WalkInInfo>> CreateWalkInAsync(WalkInRequest request, DateOnly businessDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var loaded = await PropertyScope.LoadAsync(tenant, setup, clock, cancellationToken, db);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (request.Departure <= businessDate)
        {
            return ReservationsErrors.ExtensionNotLater;
        }

        var room = (await setup.GetRoomsAsync(loaded.Value.PropertyId, cancellationToken)).SingleOrDefault(candidate => candidate.Id == request.RoomId);
        if (room is null)
        {
            return ReservationsErrors.RoomNotFound;
        }

        if (!room.IsActive)
        {
            return ReservationsErrors.RoomInactive;
        }

        // F3: the walk-in books the chosen room's type (R1, R9 inside), then holds that very room (R6).
        var booked = await booking.BookAsync(
            loaded.Value,
            businessDate,
            request.Departure,
            ReservationSource.WalkIn,
            Booker.Create(request.FirstName, request.LastName, request.Email, request.Phone, request.Language, request.VipLevel),
            notes: null,
            expectedArrivalTime: null,
            [new ReservationLineInput(room.RoomTypeId.Value, request.RatePlanId.Value, request.Adults, request.Children)],
            cancellationToken);
        if (booked.IsFailure)
        {
            return booked.Error;
        }

        var reservation = booked.Value.Reservation;
        var line = reservation.Lines[0];
        var assigned = await assignments.AssignAsync(reservation, line, request.RoomId, allowTypeChange: false, reservation.Arrival, reservation.Departure, [], cancellationToken);
        if (assigned.IsFailure)
        {
            return assigned.Error;
        }

        reservation.CheckIn(clock.UtcNow);
        var saved = await assignments.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(
            new RoomAssigned(reservation.Id.Value, line.Id, request.RoomId.Value, reservation.Arrival, reservation.Departure, IsTypeChange: false, reservation.ExpectedArrivalTime),
            cancellationToken);
        return new WalkInInfo(reservation.Id, line.Id, request.RoomId, reservation.Departure, reservation.Booker.VipLevel > 0);
    }

    public async Task<Result<ExtensionOutcome>> ExtendStayAsync(ReservationId reservationId, Guid lineId, DateOnly newDeparture, DateOnly businessDate, CancellationToken cancellationToken)
    {
        var loaded = await PropertyScope.LoadAsync(tenant, setup, clock, cancellationToken, db);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var scope = loaded.Value;
        var reservation = await ReservationLoader.LoadAsync(db, reservationId, scope.PropertyId, cancellationToken);
        if (reservation?.Line(lineId) is not { } line)
        {
            return reservation is null ? ReservationsErrors.ReservationNotFound : ReservationsErrors.LineNotFound;
        }

        if (reservation.Status != ReservationStatus.InHouse)
        {
            return ReservationsErrors.NotInHouse;
        }

        if (reservation.Lines.Count != 1)
        {
            return ReservationsErrors.ExtensionMultiLine;
        }

        if (newDeparture <= reservation.Departure)
        {
            return ReservationsErrors.ExtensionNotLater;
        }

        var segment = await ActiveSegmentOnAsync(lineId, reservation.Departure.AddDays(-1), cancellationToken, tracked: true);
        if (segment is null)
        {
            return ReservationsErrors.NoCurrentRoom;
        }

        var oldDeparture = reservation.Departure;

        // F4: the room must be free for the added nights; otherwise propose rooms free for the rest of the stay.
        if (await assignments.IsTakenAsync(segment.RoomId, oldDeparture, newDeparture, [segment.Id], cancellationToken))
        {
            var proposals = new List<PropertySetup.Contracts.RoomId>();
            var from = businessDate > reservation.Arrival ? businessDate : reservation.Arrival;
            foreach (var room in (await setup.GetRoomsAsync(scope.PropertyId, cancellationToken)).Where(room => room.IsActive && room.RoomTypeId == line.RoomTypeId && room.Id != segment.RoomId))
            {
                if (!await assignments.IsTakenAsync(room.Id, from, newDeparture, [], cancellationToken))
                {
                    proposals.Add(room.Id);
                }
            }

            return new ExtensionOutcome(false, oldDeparture, proposals);
        }

        var added = StayPricing.Nights(oldDeparture, newDeparture);
        var context = await BookingContext.LoadAsync(db, setup, scope, oldDeparture, newDeparture, cancellationToken);
        if (!context.Plans.TryGetValue(line.RatePlanId.Value, out var plan))
        {
            return ReservationsErrors.RatePlanNotSellable;
        }

        var price = context.Price(plan, line.RoomTypeId, added);
        if (price.IsFailure)
        {
            return price.Error;
        }

        var consumed = await inventory.ConsumeAsync(scope.PropertyId, StayPrice.Demand([(line.RoomTypeId, added)]), cancellationToken);
        if (consumed.IsFailure)
        {
            return consumed.Error;
        }

        line.AddNights(price.Value.Nights);
        reservation.Extend(newDeparture, clock.UtcNow);
        segment.ExtendTo(newDeparture);
        var saved = await assignments.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new ReservationModified(reservation.Id.Value, [ReservationModified.Dates]), cancellationToken);
        return new ExtensionOutcome(true, newDeparture, []);
    }

    public async Task<Result<RoomMoveInfo>> MoveRoomAsync(ReservationId reservationId, Guid lineId, RoomId roomId, bool allowTypeChange, DateOnly businessDate, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var reservation = await ReservationLoader.LoadAsync(db, reservationId, propertyId, cancellationToken);
        if (reservation?.Line(lineId) is not { } line)
        {
            return reservation is null ? ReservationsErrors.ReservationNotFound : ReservationsErrors.LineNotFound;
        }

        if (reservation.Status != ReservationStatus.InHouse)
        {
            return ReservationsErrors.NotInHouse;
        }

        var current = await ActiveSegmentOnAsync(lineId, businessDate, cancellationToken, tracked: true);
        if (current is null)
        {
            return ReservationsErrors.NoCurrentRoom;
        }

        if (current.RoomId == roomId)
        {
            return ReservationsErrors.SameRoom;
        }

        // F5: the old segment ends on the move date, the new one starts there and runs to departure (R6, R7).
        var fromRoom = current.RoomId;
        current.EndOn(businessDate);
        var assigned = await assignments.AssignAsync(reservation, line, roomId, allowTypeChange, businessDate, reservation.Departure, [current.Id], cancellationToken);
        if (assigned.IsFailure)
        {
            return assigned.Error;
        }

        var saved = await assignments.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        var segment = assigned.Value;
        await publisher.PublishAsync(
            new RoomAssigned(reservation.Id.Value, line.Id, roomId.Value, segment.From, segment.To, segment.IsTypeChange, reservation.ExpectedArrivalTime),
            cancellationToken);
        return new RoomMoveInfo(fromRoom, roomId, segment.IsTypeChange);
    }

    public async Task<Result> CheckOutAsync(ReservationId reservationId, Guid lineId, DateOnly businessDate, CancellationToken cancellationToken) =>
        tenant.PropertyId is { } propertyId
            ? await lineCheckOut.CheckOutAsync(propertyId, reservationId, lineId, businessDate, cancellationToken)
            : TenancyErrors.PropertyContextMissing;

    public Task<bool> IsRoomAssignedFromAsync(RoomId roomId, DateOnly businessDate, CancellationToken cancellationToken) =>
        db.Assignments.AnyAsync(
            assignment => assignment.RoomId == roomId && assignment.Status == AssignmentStatus.Active && assignment.To > businessDate,
            cancellationToken);

    public async Task<bool> BookerLastNameMatchesAsync(ReservationId reservationId, string lastName, CancellationToken cancellationToken)
    {
        var typed = Booker.NormalizeName(lastName);
        if (typed.Length == 0 || tenant.PropertyId is not { } propertyId)
        {
            return false;
        }

        var booked = await db.Reservations.AsNoTracking()
            .Where(reservation => reservation.Id == reservationId && reservation.PropertyId == propertyId)
            .Select(reservation => reservation.Booker.LastName)
            .SingleOrDefaultAsync(cancellationToken);
        return booked is not null && string.Equals(Booker.NormalizeName(booked), typed, StringComparison.Ordinal);
    }

    public async Task<int> MarkNoShowsAsync(DateOnly businessDate, CancellationToken cancellationToken)
    {
        var loaded = await PropertyScope.LoadAsync(tenant, setup, clock, cancellationToken, db);
        if (loaded.IsFailure)
        {
            return 0;
        }

        var scope = loaded.Value;
        var ids = await db.Reservations
            .Where(reservation => reservation.PropertyId == scope.PropertyId && reservation.Status == ReservationStatus.Confirmed && reservation.Arrival <= businessDate)
            .Select(reservation => reservation.Id)
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        foreach (var id in ids)
        {
            var reservation = (await ReservationLoader.LoadAsync(db, id, scope.PropertyId, cancellationToken))!;
            var penalty = Penalties.Due(reservation, scope.Settings, now, noShow: true);
            var release = StayPrice.Demand(reservation.Lines.Select(line => (line.RoomTypeId, line.Nights.Select(night => night.Date))))
                .ToDictionary(pair => pair.Key, pair => -pair.Value);
            var released = await inventory.ApplyAsync(scope.PropertyId, release, cancellationToken);
            if (released.IsFailure)
            {
                throw new InvalidOperationException($"Releasing a no-show's inventory failed: {released.Error}.");
            }

            reservation.MarkNoShow(penalty.Amount, now);
            await assignments.CancelAllAsync(reservation, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await publisher.PublishAsync(new ReservationNoShow(reservation.Id.Value, businessDate, penalty.Amount, penalty.Currency), cancellationToken);
        }

        return ids.Count;
    }

    public async Task<IReadOnlyDictionary<Guid, NightCharge>> GetNightPricesAsync(IReadOnlyCollection<Guid> lineIds, DateOnly night, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lineIds);
        var rows = await (
            from line in db.Set<ReservationLine>().AsNoTracking()
            join price in db.Set<ReservationNight>().AsNoTracking() on line.Id equals price.LineId
            where lineIds.Contains(line.Id) && price.Date == night
            select new { line.Id, price.Amount, line.RatePlanCode })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id, row => new NightCharge(row.Amount.Amount, row.Amount.Currency, row.RatePlanCode));
    }

    private Task<RoomAssignment?> ActiveSegmentOnAsync(Guid lineId, DateOnly night, CancellationToken cancellationToken, bool tracked = false) =>
        (tracked ? db.Assignments : db.Assignments.AsNoTracking()).SingleOrDefaultAsync(
            assignment => assignment.LineId == lineId && assignment.Status == AssignmentStatus.Active && assignment.From <= night && night < assignment.To,
            cancellationToken);
}
