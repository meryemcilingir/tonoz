using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Features.LateCharges;
using HospitalityOS.Modules.Billing.Infrastructure;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Consumers;

/// <summary>
/// Task 4.7 (owner, 2026-12-27): a recovery credit granted in GuestServices (within the B6 limit, or approved by the GM) —
/// an allowance on the stay's open folio, or after check-out a late credit for the front desk (B7). Once per action (B3),
/// under the folio's row lock like every automatic posting.
/// </summary>
internal sealed class RecoveryCompensationGrantedConsumer(BillingDbContext db, Features.Common.Folios folios, LateChargeLedger lateCharges, IClock clock)
    : IIntegrationEventHandler<RecoveryCompensationGranted>
{
    public const string SourceType = "RecoveryCredit";

    public async Task HandleAsync(RecoveryCompensationGranted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var folio = await folios.LockForStayAsync(propertyId, integrationEvent.StayId, cancellationToken)
            ?? throw new InvalidOperationException("The property has no settings; the recovery credit cannot be posted.");
        var sourceId = integrationEvent.ActionId.ToString();
        if (await db.Entries.AnyAsync(entry => entry.SourceType == SourceType && entry.SourceId == sourceId, cancellationToken)
            || await db.LateCharges.AnyAsync(charge => charge.SourceType == SourceType && charge.SourceId == sourceId, cancellationToken))
        {
            return; // B3: already posted
        }

        var amount = Money.Of(integrationEvent.Amount, integrationEvent.Currency);
        var description = $"Goodwill credit: {integrationEvent.Description}";
        if (description.Length > FolioEntry.DescriptionMaxLength)
        {
            description = description[..FolioEntry.DescriptionMaxLength];
        }

        if (!folio.IsOpen)
        {
            await lateCharges.RecordAsync(folio, LateChargeKind.Credit, amount, description, ChargeCategory.Other, SourceType, sourceId, null, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        db.Entries.Add(folio.PostAllowance(amount, description, ChargeCategory.Other, SourceType, sourceId, await folios.BusinessDateAsync(propertyId, cancellationToken), clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        await folios.ChangedAsync(folio, cancellationToken);
    }
}
