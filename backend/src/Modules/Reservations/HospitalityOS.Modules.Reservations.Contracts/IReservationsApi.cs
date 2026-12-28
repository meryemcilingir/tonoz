using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Reservations.Contracts;

/// <summary>
/// Reservations for FrontDesk (modules.md §3: FrontDesk → Reservations). Queries, plus the Reservations part of the
/// atomic stay operations of ADR-0016 — those enlist in the caller's unit of work, so a failure of either module rolls
/// back both. The FrontDesk business date is always a parameter: Reservations never derives it for these operations.
/// </summary>
public interface IReservationsApi
{
    /// <summary>
    /// The room segments of confirmed reservations (not yet checked in) that end after <paramref name="from"/>, with the
    /// booker's ETA — the Insights rebuild's arrivals (task 5.9a). Current property only.
    /// </summary>
    Task<IReadOnlyList<ArrivalSegmentInfo>> ListArrivalSegmentsAsync(DateOnly from, CancellationToken cancellationToken);

    /// <summary>
    /// GuestServices (task 3.3, owner 2026-12-25: a query edge GuestServices → Reservations): a reservation of the current
    /// property as an early check-in request needs it — status, arrival date and each line's room for the arrival night.
    /// No booker data. <see langword="null"/> when the reservation is not one of the current property.
    /// </summary>
    Task<ArrivalInfo?> GetArrivalAsync(ReservationId reservationId, CancellationToken cancellationToken);

    /// <summary>A line of a reservation of the current property, or <see langword="null"/>.</summary>
    Task<ReservationLineInfo?> GetLineAsync(ReservationId reservationId, Guid lineId, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0016 <c>CheckIn</c>, Reservations part (F1, F2): the reservation is confirmed (or already in house for another
    /// line), arrives on <paramref name="businessDate"/>, and the line has an active room assignment for that night; the
    /// reservation becomes <c>InHouse</c>. Failures: <c>reservations.not_found</c>, <c>line_not_found</c>,
    /// <c>not_confirmed</c>, <c>arrival_not_today</c>, <c>no_room_assigned</c>.
    /// </summary>
    Task<Result<CheckInInfo>> CheckInAsync(ReservationId reservationId, Guid lineId, DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0016 <c>WalkIn</c>, Reservations part (F3): a reservation arriving on <paramref name="businessDate"/> for the
    /// room's type (R9 against it), inventory consumed (R1), the room assigned (R6) and the reservation <c>InHouse</c>.
    /// </summary>
    Task<Result<WalkInInfo>> CreateWalkInAsync(WalkInRequest request, DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0016 <c>ExtendStay</c>, Reservations part (F4): consumes the inventory of the added nights (R1), prices them
    /// at the line's plan, and extends the room's segment (R6). When the room is taken for the added nights nothing
    /// changes and the outcome lists free rooms of the type to move to.
    /// </summary>
    Task<Result<ExtensionOutcome>> ExtendStayAsync(ReservationId reservationId, Guid lineId, DateOnly newDeparture, DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0016 <c>CheckOut</c>, Reservations part (ADR-0020, F7): the line departs on <paramref name="businessDate"/>,
    /// its room segment ends there, the nights an early departure leaves are released (sellable at once), and the
    /// reservation is <c>CheckedOut</c> when every line has departed. Idempotent for a line that already departed.
    /// Failures: <c>reservations.not_found</c>, <c>line_not_found</c>, <c>inventory_busy</c> (contention; retry).
    /// </summary>
    Task<Result> CheckOutAsync(ReservationId reservationId, Guid lineId, DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>
    /// Night audit step (F9, F10) — an orchestrated command, its own transaction: every reservation arriving on or before
    /// <paramref name="businessDate"/> that is still confirmed becomes a no-show; its inventory and rooms are released and
    /// the penalty from the snapshot policy is recorded as due. Idempotent: no-shows are not touched again. Returns the count.
    /// </summary>
    Task<int> MarkNoShowsAsync(DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>The snapshot price (R3) of <paramref name="night"/> for each line that has one.</summary>
    Task<IReadOnlyDictionary<Guid, NightCharge>> GetNightPricesAsync(IReadOnlyCollection<Guid> lineIds, DateOnly night, CancellationToken cancellationToken);

    /// <summary>
    /// ADR-0016 <c>MoveRoom</c>, Reservations part (F5): ends the line's current segment on <paramref name="businessDate"/>
    /// and starts one on <paramref name="roomId"/> until departure (R6; R7 unless <paramref name="allowTypeChange"/>).
    /// </summary>
    Task<Result<RoomMoveInfo>> MoveRoomAsync(ReservationId reservationId, Guid lineId, RoomId roomId, bool allowTypeChange, DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>
    /// Whether an active room segment holds <paramref name="roomId"/> for a night on or after
    /// <paramref name="businessDate"/> — a guest assigned to the room tonight or later. A query for the guarded room
    /// deactivation (ADR-0021), which has locked the room first so no new segment can appear before it commits.
    /// </summary>
    Task<bool> IsRoomAssignedFromAsync(RoomId roomId, DateOnly businessDate, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="lastName"/> is the last name of the reservation's booker — the guest verification of the
    /// static room QR (G2 path b, ADR-0022). Case, accents, spaces, hyphens and apostrophes are ignored ("Müller" matches
    /// "muller", "O'Brien" matches "obrien"). A yes/no answer: the name never leaves the Reservations module.
    /// </summary>
    Task<bool> BookerLastNameMatchesAsync(ReservationId reservationId, string lastName, CancellationToken cancellationToken);
}

/// <summary>A walk-in (F3): the room, the departure, the plan and party, and the booker (personal data).</summary>
public sealed record WalkInRequest(
    RoomId RoomId,
    DateOnly Departure,
    RatePlanId RatePlanId,
    int Adults,
    int Children,
    string FirstName,
    string LastName,
    string? Email,
    string? Phone,
    string Language,
    int VipLevel);

public sealed record WalkInInfo(ReservationId ReservationId, Guid LineId, RoomId RoomId, DateOnly Departure, bool Vip);

/// <summary>Extended (with the new departure), or not — then <c>ProposedRooms</c> are free rooms of the type for the whole new stay (F4).</summary>
public sealed record ExtensionOutcome(bool Extended, DateOnly Departure, IReadOnlyList<RoomId> ProposedRooms);

/// <summary>The price of one night of a line and the plan it was booked with.</summary>
public sealed record NightCharge(decimal Amount, string Currency, string RatePlanCode);

public sealed record RoomMoveInfo(RoomId FromRoomId, RoomId ToRoomId, bool IsTypeChange);

/// <summary>A reservation for GuestServices (task 3.3): <c>Status</c> is Confirmed/Cancelled/NoShow/InHouse/CheckedOut.</summary>
public sealed record ArrivalInfo(ReservationId ReservationId, string Status, DateOnly Arrival, IReadOnlyList<ArrivalLineInfo> Lines);

/// <summary>A line and the room assigned for the arrival night, if any.</summary>
public sealed record ArrivalLineInfo(Guid LineId, RoomId? RoomId);

/// <summary>A reservation line as FrontDesk sees it; <c>RoomId</c> is the room assigned for the arrival night, if any.</summary>
public sealed record ReservationLineInfo(
    ReservationId ReservationId,
    Guid LineId,
    string ConfirmationNumber,
    string Status,
    DateOnly Arrival,
    DateOnly Departure,
    RoomTypeId RoomTypeId,
    RoomId? RoomId,
    bool Vip);

/// <summary>What a check-in needs from the reservation: the assigned room and the stay's dates.</summary>
public sealed record CheckInInfo(RoomId RoomId, DateOnly Arrival, DateOnly Departure, bool Vip);

/// <summary>A room segment <c>[From, To)</c> of a line before check-in.</summary>
public sealed record ArrivalSegmentInfo(Guid ReservationId, Guid LineId, Guid RoomId, DateOnly From, DateOnly To, TimeOnly? ExpectedArrivalTime);
