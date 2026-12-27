namespace HospitalityOS.Modules.Billing.Contracts;

/// <summary>
/// The guest's own bill for the Concierge's read-only tool <c>get_my_folio_summary</c> (task 4.1, ADR-0033; modules.md §3:
/// Concierge → Billing, a query). The stay comes from the guest's session (A1). Opens its own unit of work: call it outside one.
/// </summary>
public interface IGuestFolioSummaries
{
    /// <summary>The stay's folio summary, or <see langword="null"/> when the stay has no folio (yet).</summary>
    Task<GuestFolioSummary?> GetAsync(Guid stayId, CancellationToken cancellationToken);
}

/// <summary>Balance, totals and the most recent lines (newest first) — what the guest sees on My bill, no ids or staff.</summary>
public sealed record GuestFolioSummary(decimal Balance, decimal TotalCharges, decimal TotalPayments, string Currency, IReadOnlyList<GuestFolioSummaryLine> RecentLines);

/// <summary>One line of the bill: what, on which business date, how much (negative: lowers the balance).</summary>
public sealed record GuestFolioSummaryLine(string Description, DateOnly BusinessDate, decimal Amount);
