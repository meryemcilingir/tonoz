using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Billing.Domain;

internal enum FolioStatus
{
    Open,
    Closed,
}

/// <summary>
/// The guest's bill for one stay (entities.md, Billing; ADR-0010). Entries are append-only; the balance is cached here in
/// the same transaction and always derivable from the entries (B2). Only the property currency (B4); a closed folio
/// rejects postings (F6).
/// </summary>
internal sealed class Folio
{
    private Folio()
    {
        Currency = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid StayId { get; private set; }

    public FolioStatus Status { get; private set; }

    public string Currency { get; private set; }

    /// <summary>Cached B2 balance (positive = the guest owes).</summary>
    public decimal Balance { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: concurrent postings serialise on the cached balance.</summary>
    public uint RowVersion { get; private set; }

    public bool IsOpen => Status == FolioStatus.Open;

    public static Folio Open(TenantId tenantId, PropertyId propertyId, Guid stayId, string currency, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        StayId = stayId,
        Status = FolioStatus.Open,
        Currency = Money.Zero(currency).Currency,
        OpenedAt = now,
    };

    public FolioEntry PostCharge(Money amount, string description, ChargeCategory category, string? sourceType, string? sourceId, DateOnly businessDate, UserId? by, DateTimeOffset now) =>
        Apply(FolioEntry.Charge(this, Checked(amount), description, category, sourceType, sourceId, businessDate, by, now));

    /// <summary>A goodwill credit (task 4.7): once per source (B3), lowers the balance.</summary>
    public FolioEntry PostAllowance(Money amount, string description, ChargeCategory category, string sourceType, string sourceId, DateOnly businessDate, DateTimeOffset now) =>
        Apply(FolioEntry.Allowance(this, Checked(amount), description, category, sourceType, sourceId, businessDate, now));

    public FolioEntry RecordPayment(Money amount, PaymentMethod method, string? reference, DateOnly businessDate, UserId? by, DateTimeOffset now) =>
        Apply(FolioEntry.Payment(this, Checked(amount), method, reference, businessDate, by, now));

    /// <summary>B1: corrects <paramref name="original"/> by at most its amount; reversals themselves are not reversed.</summary>
    public FolioEntry Reverse(FolioEntry original, Money amount, string reason, DateOnly businessDate, UserId? by, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.FolioId != Id || original.Type == EntryType.Reversal || Checked(amount) > original.Amount)
        {
            throw new InvalidOperationException("A reversal corrects a charge or payment of this folio by at most its amount (B1).");
        }

        return Apply(FolioEntry.Reversal(this, original, amount, reason, businessDate, by, now));
    }

    /// <summary>F6: closes with balance 0.</summary>
    public void Close(DateTimeOffset now)
    {
        EnsureOpen();
        if (Balance != 0m)
        {
            throw new InvalidOperationException("A folio closes only with balance 0 (F6).");
        }

        Status = FolioStatus.Closed;
        ClosedAt = now;
    }

    private Money Checked(Money amount)
    {
        ArgumentNullException.ThrowIfNull(amount);
        EnsureOpen();
        if (amount.Currency != Currency)
        {
            throw new CurrencyMismatchException(Currency, amount.Currency);
        }

        return amount;
    }

    private FolioEntry Apply(FolioEntry entry)
    {
        Balance += entry.SignedAmount;
        return entry;
    }

    private void EnsureOpen()
    {
        if (Status != FolioStatus.Open)
        {
            throw new InvalidOperationException("A closed folio rejects postings (F6).");
        }
    }
}
