using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Billing.Contracts;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Api;

/// <summary><see cref="IBillingOpenWork"/>: open = no resolution row (B7), as the Late charges page's "open" filter.</summary>
internal sealed class BillingOpenWork(BillingDbContext db) : IBillingOpenWork
{
    public async Task<IReadOnlyList<OpenLateCharge>> ListOpenLateChargesAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var rows = await db.LateCharges.AsNoTracking()
            .Where(charge => charge.PropertyId == propertyId && !db.LateChargeResolutions.Any(resolution => resolution.LateChargeId == charge.Id))
            .OrderBy(charge => charge.RecordedAt)
            .Select(charge => new { charge.Id, charge.RoomNumber, charge.Category, charge.Kind, charge.Amount.Amount, charge.Amount.Currency, charge.RecordedAt })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new OpenLateCharge(
            row.Id,
            row.RoomNumber,
            row.Category.ToString(),
            row.Kind == LateChargeKind.Credit ? -row.Amount : row.Amount,
            row.Currency,
            row.RecordedAt))];
    }
}
