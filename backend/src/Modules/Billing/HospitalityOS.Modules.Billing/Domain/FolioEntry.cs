using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Billing.Domain;

internal enum EntryType
{
    Charge,
    Payment,
    Reversal,

    /// <summary>
    /// A goodwill credit (task 4.7, a recovery case's compensation): lowers the balance like a payment, but is no money
    /// received — revenue reports deduct it from its category.
    /// </summary>
    Allowance,
}

internal enum ChargeCategory
{
    Room,
    FoodAndBeverage,
    Service,
    Penalty,
    Other,
}

internal enum PaymentMethod
{
    Cash,
    Card,
    BankTransfer,
    Other,
}

/// <summary>
/// One line of the folio ledger (ADR-0010). <b>Insert-only</b>: the application role has no UPDATE or DELETE on the
/// table (B1). Amounts are positive; the type gives the direction (B2): a charge raises the balance, a payment lowers it,
/// a reversal undoes its original (<see cref="ReversedType"/>). Each source posts once: unique (source type, source id) (B3).
/// </summary>
internal sealed class FolioEntry
{
    public const int DescriptionMaxLength = 200;
    public const int ReferenceMaxLength = 100;
    public const int SourceMaxLength = 100;

    private FolioEntry()
    {
        Amount = null!;
        Description = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid FolioId { get; private set; }

    public EntryType Type { get; private set; }

    /// <summary>Positive, in the folio currency (B4).</summary>
    public Money Amount { get; private set; }

    public string Description { get; private set; }

    public ChargeCategory? Category { get; private set; }

    public string? SourceType { get; private set; }

    public string? SourceId { get; private set; }

    public DateOnly BusinessDate { get; private set; }

    /// <summary>For a reversal: the entry it corrects (B1: once).</summary>
    public Guid? ReversesEntryId { get; private set; }

    /// <summary>For a reversal: the type of the corrected entry, so the balance is derivable from this row alone (B2).</summary>
    public EntryType? ReversedType { get; private set; }

    public PaymentMethod? PaymentMethod { get; private set; }

    public string? PaymentReference { get; private set; }

    public UserId? PostedBy { get; private set; }

    public DateTimeOffset PostedAt { get; private set; }

    /// <summary>B2: + charges, − payments and allowances, − reversals of charges, + reversals of payments and allowances.</summary>
    public decimal SignedAmount => Type switch
    {
        EntryType.Charge => Amount.Amount,
        EntryType.Payment or EntryType.Allowance => -Amount.Amount,
        EntryType.Reversal => ReversedType is EntryType.Payment or EntryType.Allowance ? Amount.Amount : -Amount.Amount,
        _ => throw new InvalidOperationException($"Unknown entry type {Type}."),
    };

    internal static FolioEntry Charge(Folio folio, Money amount, string description, ChargeCategory category, string? sourceType, string? sourceId, DateOnly businessDate, UserId? by, DateTimeOffset now) =>
        New(folio, EntryType.Charge, amount, description, businessDate, by, now, entry =>
        {
            entry.Category = category;
            entry.SourceType = sourceType;
            entry.SourceId = sourceId;
        });

    internal static FolioEntry Allowance(Folio folio, Money amount, string description, ChargeCategory category, string sourceType, string sourceId, DateOnly businessDate, DateTimeOffset now) =>
        New(folio, EntryType.Allowance, amount, description, businessDate, null, now, entry =>
        {
            entry.Category = category;
            entry.SourceType = sourceType;
            entry.SourceId = sourceId;
        });

    internal static FolioEntry Payment(Folio folio, Money amount, PaymentMethod method, string? reference, DateOnly businessDate, UserId? by, DateTimeOffset now) =>
        New(folio, EntryType.Payment, amount, $"Payment ({method})", businessDate, by, now, entry =>
        {
            entry.PaymentMethod = method;
            entry.PaymentReference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        });

    internal static FolioEntry Reversal(Folio folio, FolioEntry original, Money amount, string reason, DateOnly businessDate, UserId? by, DateTimeOffset now) =>
        New(folio, EntryType.Reversal, amount, reason, businessDate, by, now, entry =>
        {
            entry.ReversesEntryId = original.Id;
            entry.ReversedType = original.Type;
            entry.Category = original.Category;
        });

    private static FolioEntry New(Folio folio, EntryType type, Money amount, string description, DateOnly businessDate, UserId? by, DateTimeOffset now, Action<FolioEntry> details)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (amount.IsZero || amount.IsNegative)
        {
            throw new ArgumentException("Folio amounts are positive; the type gives the direction.", nameof(amount));
        }

        var entry = new FolioEntry
        {
            Id = Guid.CreateVersion7(now),
            TenantId = folio.TenantId,
            PropertyId = folio.PropertyId,
            FolioId = folio.Id,
            Type = type,
            Amount = amount,
            Description = description.Trim(),
            BusinessDate = businessDate,
            PostedBy = by,
            PostedAt = now,
        };
        details(entry);
        return entry;
    }
}
