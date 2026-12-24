using System.Security.Cryptography;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Reservations.Contracts;

namespace HospitalityOS.Modules.Reservations.Domain.Reservations;

/// <summary>
/// A booking (entities.md): stay dates <c>[Arrival, Departure)</c> (R2), one or more lines (rooms), the booker and the
/// price snapshot (R3). Created <see cref="ReservationStatus.Confirmed"/> only after its inventory was consumed (R1).
/// Not <c>[Audited]</c>: the audit log would copy the booker's personal data; the event and the reservation itself are
/// the record.
/// </summary>
internal sealed class Reservation
{
    public const int ConfirmationNumberLength = 8;
    public const int NotesMaxLength = 2000;

    // No 0/O, 1/I/L: read out over the phone without mistakes.
    private const string ConfirmationAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    private readonly List<ReservationLine> _lines = [];

    private Reservation()
    {
        ConfirmationNumber = string.Empty;
        Currency = string.Empty;
        Booker = null!;
    }

    public ReservationId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    /// <summary>8 characters, unique per tenant, given to the guest.</summary>
    public string ConfirmationNumber { get; private set; }

    public ReservationStatus Status { get; private set; }

    public DateOnly Arrival { get; private set; }

    public DateOnly Departure { get; private set; }

    public ReservationSource Source { get; private set; }

    public Booker Booker { get; private set; }

    /// <summary>The booker's Guests profile, linked in the booking transaction (task 3.7, ADR-0025); null for older bookings.</summary>
    public Guid? BookerGuestId { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>
    /// The time of day the guest expects to arrive (property local time), if known — shown with today's arrivals and used
    /// by the housekeeping priority (H5, task 2.2).
    /// </summary>
    public TimeOnly? ExpectedArrivalTime { get; private set; }

    /// <summary>The property currency at booking; every night of every line is in it (B4).</summary>
    public string Currency { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Last change; every change writes the reservation row, so its <c>xmin</c> guards the lines too.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>R4: the penalty computed from the snapshot policies at cancellation (0 inside the free period), recorded as due.</summary>
    public decimal? CancellationPenalty { get; private set; }

    public UserId? CreatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: concurrent edits (1.6) answer 409.</summary>
    public uint RowVersion { get; private set; }

    public IReadOnlyList<ReservationLine> Lines => _lines;

    public Money Total => _lines.Select(line => line.Total).Aggregate((sum, amount) => sum + amount);

    /// <summary>A confirmed reservation; the caller has consumed the inventory of every line in the same transaction.</summary>
    public static Reservation Create(
        TenantId tenantId,
        PropertyId propertyId,
        DateOnly arrival,
        DateOnly departure,
        ReservationSource source,
        Booker booker,
        string? notes,
        TimeOnly? expectedArrivalTime,
        string currency,
        UserId? createdBy,
        DateTimeOffset now,
        Func<ReservationId, IEnumerable<ReservationLine>> lines)
    {
        ArgumentNullException.ThrowIfNull(booker);
        ArgumentNullException.ThrowIfNull(lines);
        if (departure <= arrival)
        {
            throw new ArgumentException("Departure must be after arrival (R2).", nameof(departure));
        }

        var reservation = new Reservation
        {
            Id = ReservationId.New(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            ConfirmationNumber = NewConfirmationNumber(),
            Status = ReservationStatus.Confirmed,
            Arrival = arrival,
            Departure = departure,
            Source = source,
            Booker = booker,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            ExpectedArrivalTime = expectedArrivalTime,
            Currency = Money.Zero(currency).Currency,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = createdBy,
        };
        reservation._lines.AddRange(lines(reservation.Id));
        if (reservation._lines.Count == 0 || reservation._lines.Any(line => line.Nights.Count != departure.DayNumber - arrival.DayNumber))
        {
            throw new ArgumentException("Every line prices every night of the stay (R2, R3).", nameof(lines));
        }

        return reservation;
    }

    /// <summary>
    /// R5: new dates and lines. The caller has already released and re-consumed the inventory in the same transaction;
    /// a failure there leaves the reservation unchanged (the transaction rolls back).
    /// </summary>
    /// <exception cref="InvalidOperationException">The reservation is not <see cref="ReservationStatus.Confirmed"/>.</exception>
    public void Modify(DateOnly arrival, DateOnly departure, IReadOnlyCollection<ReservationLine> removed, IEnumerable<ReservationLine> added, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(added);
        EnsureConfirmed();
        if (departure <= arrival)
        {
            throw new ArgumentException("Departure must be after arrival (R2).", nameof(departure));
        }

        Arrival = arrival;
        Departure = departure;
        _lines.RemoveAll(removed.Contains);
        _lines.AddRange(added);
        if (_lines.Count == 0 || _lines.Any(line => line.Nights.Count != departure.DayNumber - arrival.DayNumber))
        {
            throw new InvalidOperationException("Every line prices every night of the stay (R2, R3).");
        }

        UpdatedAt = now;
    }

    /// <summary>R4: cancelled with the penalty due (0 inside the free period). The caller released the inventory.</summary>
    public void Cancel(decimal penalty, DateTimeOffset now)
    {
        EnsureConfirmed();
        if (penalty < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(penalty), "A penalty is not negative.");
        }

        Status = ReservationStatus.Cancelled;
        CancelledAt = now;
        CancellationPenalty = penalty;
        UpdatedAt = now;
    }

    /// <summary>F2: a line was checked in; the reservation is in house (other lines may follow).</summary>
    public void CheckIn(DateTimeOffset now)
    {
        if (Status is not (ReservationStatus.Confirmed or ReservationStatus.InHouse))
        {
            throw new InvalidOperationException($"A {Status} reservation cannot be checked in.");
        }

        Status = ReservationStatus.InHouse;
        UpdatedAt = now;
    }

    /// <summary>F4: an in-house, one-room reservation now ends on <paramref name="departure"/>; the line has priced the added nights.</summary>
    public void Extend(DateOnly departure, DateTimeOffset now)
    {
        if (Status != ReservationStatus.InHouse || departure <= Departure)
        {
            throw new InvalidOperationException("Only an in-house reservation is extended, and only to a later departure.");
        }

        Departure = departure;
        if (_lines.Any(line => line.Nights.Count != departure.DayNumber - Arrival.DayNumber))
        {
            throw new InvalidOperationException("Every line prices every night of the stay (R2, R3).");
        }

        UpdatedAt = now;
    }

    /// <summary>A line's stay checked out; the reservation is checked out once every line has.</summary>
    public void CheckOutLine(Guid lineId, DateOnly businessDate, DateTimeOffset now)
    {
        var line = Line(lineId) ?? throw new ArgumentException("Unknown line.", nameof(lineId));
        line.Depart(businessDate);
        if (_lines.All(candidate => candidate.DepartedOn is not null))
        {
            Status = ReservationStatus.CheckedOut;
        }

        UpdatedAt = now;
    }

    /// <summary>F9: the guest did not arrive; the penalty (F10) is recorded as due. The caller released inventory and rooms.</summary>
    public void MarkNoShow(decimal penalty, DateTimeOffset now)
    {
        EnsureConfirmed();
        Status = ReservationStatus.NoShow;
        CancellationPenalty = penalty;
        CancelledAt = now;
        UpdatedAt = now;
    }

    public ReservationLine? Line(Guid lineId) => _lines.SingleOrDefault(line => line.Id == lineId);

    private void EnsureConfirmed()
    {
        if (Status != ReservationStatus.Confirmed)
        {
            throw new InvalidOperationException($"Only confirmed reservations can change; this one is {Status}.");
        }
    }

    private static string NewConfirmationNumber() =>
        string.Create(ConfirmationNumberLength, 0, (chars, _) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = ConfirmationAlphabet[RandomNumberGenerator.GetInt32(ConfirmationAlphabet.Length)];
            }
        });

    /// <summary>The booker's guest profile (ADR-0025).</summary>
    public void LinkGuest(Guid guestId) => BookerGuestId = guestId;

    /// <summary>GDPR erasure of the guest (task 3.7): the booker snapshot keeps no name or contact data.</summary>
    public void EraseBooker(DateTimeOffset now)
    {
        Booker = new Booker("Erased", "guest", null, null, Booker.Language, 0);
        Notes = null;
        UpdatedAt = now;
    }
}
