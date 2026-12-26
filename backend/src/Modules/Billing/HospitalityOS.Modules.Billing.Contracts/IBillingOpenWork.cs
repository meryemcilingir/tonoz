using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Billing.Contracts;

/// <summary>
/// The late charges still open for the open-items rebuild of the shift handover (owner, 2026-12-26; ADR-0031 amendment): a maintenance job an
/// administrator runs outside normal run time, an orchestrator of the same kind as the Insights rebuild (modules.md §2).
/// Only that job may call it; at run time Notifications learns about late charges from events only. Runs in the caller's
/// tenant context (RLS); no personal data.
/// </summary>
public interface IBillingOpenWork
{
    /// <summary>Late charges of the property without a resolution (settled, written off or cancelled), oldest first.</summary>
    Task<IReadOnlyList<OpenLateCharge>> ListOpenLateChargesAsync(PropertyId propertyId, CancellationToken cancellationToken);
}

/// <summary>
/// An open late charge as <c>late-charge-recorded</c> describes it; <paramref name="SignedAmount"/> is negative for a credit
/// (the guest is owed it), as the handover lists it.
/// </summary>
public sealed record OpenLateCharge(Guid LateChargeId, string? RoomNumber, string Category, decimal SignedAmount, string Currency, DateTimeOffset RecordedAt);
