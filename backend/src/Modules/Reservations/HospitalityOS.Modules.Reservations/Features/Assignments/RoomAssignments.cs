using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Domain.Assignments;
using HospitalityOS.Modules.Reservations.Domain.Reservations;
using HospitalityOS.Modules.Reservations.Features.Common;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalityOS.Modules.Reservations.Features.Assignments;

/// <summary>
/// Room assignment rules shared by the assignment endpoints, modification (R5), cancellation and the FrontDesk
/// operations (check-in, walk-in, extension, room move): R6 (no overlapping active segments per room — checked here,
/// guarded by the <c>EXCLUDE</c> constraint) and R7 (type match unless recorded).
/// </summary>
internal sealed class RoomAssignments(
    ReservationsDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IClock clock)
{
    /// <summary>The active segments of the reservation's lines.</summary>
    public Task<List<Domain.Assignments.RoomAssignment>> ActiveOfAsync(Reservation reservation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        return db.Assignments
            .Where(assignment => assignment.ReservationId == reservation.Id && assignment.Status == AssignmentStatus.Active)
            .OrderBy(assignment => assignment.From)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Whether the room cannot take <c>[from, to)</c>: an active segment other than <paramref name="except"/> overlaps (R6),
    /// or an out-of-order/out-of-service period does (M3, task 2.3). Extensions and suggestions skip such rooms too.
    /// </summary>
    public async Task<bool> IsTakenAsync(RoomId roomId, DateOnly from, DateOnly to, IReadOnlyCollection<Guid> except, CancellationToken cancellationToken) =>
        await db.Assignments.AnyAsync(
            assignment => assignment.RoomId == roomId && assignment.Status == AssignmentStatus.Active
                && assignment.From < to && from < assignment.To && !except.Contains(assignment.Id),
            cancellationToken)
        || await IsBlockedAsync(roomId, from, to, cancellationToken);

    /// <summary>M3: an out-of-order or out-of-service period of the room overlaps <c>[from, to)</c>.</summary>
    public Task<bool> IsBlockedAsync(RoomId roomId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.RoomBlocks.AnyAsync(block => block.RoomId == roomId && block.From < to && (block.To == null || from < block.To) && (block.To == null || block.From < block.To), cancellationToken);

    /// <summary>For each segment overlapping a block of its room: the block's kind (M2 flag in the reservation view).</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> BlockedSegmentsAsync(IEnumerable<Domain.Assignments.RoomAssignment> segments, CancellationToken cancellationToken)
    {
        var list = segments.ToList();
        var rooms = list.Select(segment => segment.RoomId).Distinct().ToList();
        if (rooms.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var blocks = await db.RoomBlocks.AsNoTracking().Where(block => rooms.Contains(block.RoomId)).ToListAsync(cancellationToken);
        var flags = new Dictionary<Guid, string>();
        foreach (var segment in list)
        {
            var block = blocks.FirstOrDefault(candidate => candidate.RoomId == segment.RoomId && candidate.From < segment.To
                && (candidate.To is null || (segment.From < candidate.To && candidate.From < candidate.To)));
            if (block is not null)
            {
                flags[segment.Id] = block.Kind.ToString();
            }
        }

        return flags;
    }

    /// <summary>
    /// Assigns <paramref name="roomId"/> to the line for <c>[from, to)</c>: the room must be an active room of the property
    /// (404 / 422; read under a shared row lock, ADR-0021), of the line's type unless <paramref name="allowTypeChange"/> (R7, 422), and free (R6, 409). Not saved.
    /// </summary>
    public async Task<Result<Domain.Assignments.RoomAssignment>> AssignAsync(
        Reservation reservation,
        ReservationLine line,
        RoomId roomId,
        bool allowTypeChange,
        DateOnly from,
        DateOnly to,
        IReadOnlyCollection<Guid> replacing,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(line);
        // ADR-0021: a shared lock on the room, so a deactivation cannot pass its checks while this segment is being added.
        var room = await setup.LockRoomAsync(reservation.PropertyId, roomId, exclusive: false, cancellationToken);
        if (room is null)
        {
            return ReservationsErrors.RoomNotFound;
        }

        if (!room.IsActive)
        {
            return ReservationsErrors.RoomInactive;
        }

        var typeChange = room.RoomTypeId != line.RoomTypeId;
        if (typeChange && !allowTypeChange)
        {
            return ReservationsErrors.RoomTypeMismatch;
        }

        if (await IsBlockedAsync(roomId, from, to, cancellationToken))
        {
            return ReservationsErrors.RoomOutOfService;
        }

        if (await IsTakenAsync(roomId, from, to, replacing, cancellationToken))
        {
            return ReservationsErrors.RoomAlreadyAssigned;
        }

        var assignment = Domain.Assignments.RoomAssignment.Create(
            tenant.RequireTenantId(), reservation.PropertyId, reservation.Id, line.Id, roomId, room.RoomTypeId, typeChange, from, to, currentUser.UserId, clock.UtcNow);
        db.Assignments.Add(assignment);
        return assignment;
    }

    /// <summary>
    /// Saves, translating the <c>EXCLUDE</c> constraint (23P01, or 40P01 when two conflicting inserts deadlock: a concurrent
    /// assignment won the race, R6) into 409
    /// <c>reservations.room_already_assigned</c>.
    /// </summary>
    public async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception exception) when (PostgresErrors.Is(exception, PostgresErrorCodes.ExclusionViolation, PostgresErrorCodes.DeadlockDetected))
        {
            // Concurrent conflicting inserts wait on each other's tuple in the exclusion index; PostgreSQL may resolve that
            // as a deadlock (40P01, which Npgsql's execution strategy wraps as a transient failure) instead of 23P01 —
            // either way this request lost the race for the room (seen in CI).
            return ReservationsErrors.RoomAlreadyAssigned;
        }
    }

    /// <summary>
    /// After a modification (R5): a segment stays — moved to the new dates — only if its line still exists, the room still
    /// fits the line's type (same type, or a recorded upgrade/downgrade of a line whose type did not change, R7) and the
    /// room is free for the new period (R6). Every other segment is cancelled and returned (the line needs a new room).
    /// </summary>
    public async Task<IReadOnlyList<Domain.Assignments.RoomAssignment>> ReconcileAsync(
        Reservation reservation,
        IReadOnlyDictionary<Guid, PropertySetup.Contracts.RoomTypeId> oldLineTypes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(oldLineTypes);
        var cancelled = new List<Domain.Assignments.RoomAssignment>();
        foreach (var assignment in await ActiveOfAsync(reservation, cancellationToken))
        {
            var line = reservation.Line(assignment.LineId);
            var typeFits = line is not null
                && (assignment.RoomTypeId == line.RoomTypeId
                    || (assignment.IsTypeChange && oldLineTypes.TryGetValue(line.Id, out var oldType) && oldType == line.RoomTypeId));
            if (typeFits && !await IsTakenAsync(assignment.RoomId, reservation.Arrival, reservation.Departure, [assignment.Id], cancellationToken))
            {
                assignment.Reschedule(reservation.Arrival, reservation.Departure);
                await publisher.PublishAsync(
                    new RoomAssigned(reservation.Id.Value, assignment.LineId, assignment.RoomId.Value, assignment.From, assignment.To, assignment.IsTypeChange, reservation.ExpectedArrivalTime),
                    cancellationToken);
            }
            else
            {
                await ReleaseAsync(assignment, cancellationToken);
                cancelled.Add(assignment);
            }
        }

        return cancelled;
    }

    /// <summary>Cancels every active segment of the reservation (cancellation, no-show).</summary>
    public async Task CancelAllAsync(Reservation reservation, CancellationToken cancellationToken)
    {
        foreach (var assignment in await ActiveOfAsync(reservation, cancellationToken))
        {
            await ReleaseAsync(assignment, cancellationToken);
        }
    }

    /// <summary>Cancels one segment and publishes <c>reservations.room-unassigned</c> (task 2.5) in the same unit of work.</summary>
    public async Task ReleaseAsync(Domain.Assignments.RoomAssignment segment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(segment);
        segment.Cancel();
        await publisher.PublishAsync(new RoomUnassigned(segment.ReservationId.Value, segment.LineId, segment.RoomId.Value, segment.From, segment.To), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> RoomNumbersAsync(PropertyId propertyId, CancellationToken cancellationToken) =>
        (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id.Value, room => room.Number);
}
