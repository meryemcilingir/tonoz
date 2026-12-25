using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Billing.Domain;

internal enum LateChargeKind
{
    /// <summary>The guest owes it: a charge that reached Billing after the stay's folio had closed.</summary>
    Charge,

    /// <summary>The hotel owes it back: a cancellation of something already on the closed folio or already settled.</summary>
    Credit,
}

internal enum LateChargeOutcome
{
    /// <summary>Money moved: the guest paid the charge (or was refunded the credit). Payment method recorded.</summary>
    Settled,

    /// <summary>The hotel gives it up (uncollectable charge, credit not claimed), with a reason. B6 limit applies.</summary>
    WrittenOff,

    /// <summary>The source was cancelled before anyone settled it (e.g. a room-service order cancelled after delivery).</summary>
    Cancelled,
}

/// <summary>
/// B7: an amount for a stay whose folio was already closed (ADR-0028). The closed folio stays closed (F6); the late charge
/// sits in the stay's late charges account for the front desk to settle or write off. <b>Insert-only</b> like folio
/// entries (ADR-0010); a late charge is resolved once by a <see cref="LateChargeResolution"/>. One per source and kind
/// (unique index): a source that is charged late is never charged twice, and never also on the folio (the consumer decides
/// under the folio's row lock).
/// </summary>
internal sealed class LateCharge
{
    private LateCharge()
    {
        Amount = null!;
        Description = string.Empty;
        SourceType = string.Empty;
        SourceId = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid StayId { get; private set; }

    /// <summary>The closed folio of the stay (kept closed).</summary>
    public Guid FolioId { get; private set; }

    public LateChargeKind Kind { get; private set; }

    /// <summary>Positive, in the folio currency (B4); <see cref="Kind"/> gives the direction.</summary>
    public Money Amount { get; private set; }

    public string Description { get; private set; }

    public ChargeCategory Category { get; private set; }

    public string SourceType { get; private set; }

    public string SourceId { get; private set; }

    public string? RoomNumber { get; private set; }

    /// <summary>Billing's business date when it arrived.</summary>
    public DateOnly BusinessDate { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static LateCharge Record(
        Folio folio, LateChargeKind kind, Money amount, string description, ChargeCategory category, string sourceType, string sourceId, string? roomNumber,
        DateOnly businessDate, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (folio.IsOpen)
        {
            throw new InvalidOperationException("An open folio takes the charge itself; late charges are for closed folios (B7).");
        }

        if (amount.Currency != folio.Currency)
        {
            throw new CurrencyMismatchException(folio.Currency, amount.Currency);
        }

        if (amount.IsZero || amount.IsNegative)
        {
            throw new ArgumentException("Late charge amounts are positive; the kind gives the direction.", nameof(amount));
        }

        return new LateCharge
        {
            Id = Guid.CreateVersion7(now),
            TenantId = folio.TenantId,
            PropertyId = folio.PropertyId,
            StayId = folio.StayId,
            FolioId = folio.Id,
            Kind = kind,
            Amount = amount,
            Description = description.Trim(),
            Category = category,
            SourceType = sourceType,
            SourceId = sourceId,
            RoomNumber = roomNumber,
            BusinessDate = businessDate,
            RecordedAt = now,
        };
    }
}

/// <summary>
/// How a <see cref="LateCharge"/> was resolved, once (unique on the late charge: a settle racing a write-off or a
/// cancellation lets exactly one win). Insert-only and audited (who, when, how).
/// </summary>
[Audited]
internal sealed class LateChargeResolution
{
    public const int ReasonMaxLength = 200;

    private LateChargeResolution()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid LateChargeId { get; private set; }

    public LateChargeOutcome Outcome { get; private set; }

    public PaymentMethod? PaymentMethod { get; private set; }

    public string? PaymentReference { get; private set; }

    public string? Reason { get; private set; }

    public DateOnly BusinessDate { get; private set; }

    public UserId? ResolvedBy { get; private set; }

    public DateTimeOffset ResolvedAt { get; private set; }

    public static LateChargeResolution Settle(LateCharge charge, PaymentMethod method, string? reference, DateOnly businessDate, UserId? by, DateTimeOffset now) =>
        New(charge, LateChargeOutcome.Settled, businessDate, by, now, resolution =>
        {
            resolution.PaymentMethod = method;
            resolution.PaymentReference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        });

    public static LateChargeResolution WriteOff(LateCharge charge, string reason, DateOnly businessDate, UserId? by, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return New(charge, LateChargeOutcome.WrittenOff, businessDate, by, now, resolution => resolution.Reason = reason.Trim());
    }

    public static LateChargeResolution Cancel(LateCharge charge, string reason, DateOnly businessDate, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return New(charge, LateChargeOutcome.Cancelled, businessDate, null, now, resolution => resolution.Reason = reason.Trim());
    }

    private static LateChargeResolution New(LateCharge charge, LateChargeOutcome outcome, DateOnly businessDate, UserId? by, DateTimeOffset now, Action<LateChargeResolution> details)
    {
        ArgumentNullException.ThrowIfNull(charge);
        var resolution = new LateChargeResolution
        {
            Id = Guid.CreateVersion7(now),
            TenantId = charge.TenantId,
            PropertyId = charge.PropertyId,
            LateChargeId = charge.Id,
            Outcome = outcome,
            BusinessDate = businessDate,
            ResolvedBy = by,
            ResolvedAt = now,
        };
        details(resolution);
        return resolution;
    }
}
