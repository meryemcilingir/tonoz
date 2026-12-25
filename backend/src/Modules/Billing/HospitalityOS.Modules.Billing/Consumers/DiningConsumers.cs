using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Features.LateCharges;
using HospitalityOS.Modules.Billing.Infrastructure;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Consumers;

/// <summary>
/// D3: a delivered room-service order is charged to the stay's folio — on Billing's current business date (a closed day
/// never receives entries), with the business date the order was placed on in the description (ADR-0027 §4). B3: once per
/// order (source <c>DiningOrder</c> / order id). B7 (ADR-0028): when the folio closed first (check-out in the seconds
/// between), the charge goes to the stay's late charges account instead — never to the failed events. The decision is
/// taken under the folio's row lock, which the check-out's close takes too, so the charge lands exactly once.
/// </summary>
internal sealed class OrderDeliveredConsumer(BillingDbContext db, Features.Common.Folios folios, LateChargeLedger lateCharges, IIntegrationEventPublisher publisher, IClock clock)
    : IIntegrationEventHandler<OrderDelivered>
{
    public const string SourceType = "DiningOrder";

    public async Task HandleAsync(OrderDelivered integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || !integrationEvent.ChargeToRoom)
        {
            return;
        }

        var folio = await folios.LockForStayAsync(propertyId, integrationEvent.StayId, cancellationToken)
            ?? throw new InvalidOperationException("The property has no settings; the room-service charge cannot be posted.");
        var sourceId = integrationEvent.OrderId.ToString();
        if (await db.Entries.AnyAsync(entry => entry.SourceType == SourceType && entry.SourceId == sourceId, cancellationToken)
            || await db.LateCharges.AnyAsync(charge => charge.Kind == LateChargeKind.Charge && charge.SourceType == SourceType && charge.SourceId == sourceId, cancellationToken))
        {
            return; // B3/B7: already posted, on the folio or as a late charge
        }

        var amount = Money.Of(integrationEvent.Total, integrationEvent.Currency);
        var description = $"Room service {integrationEvent.BusinessDate:O}";
        if (!folio.IsOpen)
        {
            await lateCharges.RecordAsync(folio, LateChargeKind.Charge, amount, description, ChargeCategory.FoodAndBeverage, SourceType, sourceId, integrationEvent.RoomNumber, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var businessDate = await folios.BusinessDateAsync(propertyId, cancellationToken);
        var entry = folio.PostCharge(amount, description, ChargeCategory.FoodAndBeverage, SourceType, sourceId, businessDate, null, clock.UtcNow);
        db.Entries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(
            new ChargePosted(folio.Id, folio.StayId, entry.Id, amount.Amount, amount.Currency, nameof(ChargeCategory.FoodAndBeverage), SourceType, sourceId),
            cancellationToken);
        await folios.ChangedAsync(folio, cancellationToken);
    }
}

/// <summary>
/// D3: a room-service order cancelled after delivery (<c>AfterCharge</c>) is corrected where its charge is: a reversal on
/// the open folio (B1, once); a late charge nobody settled yet is resolved as cancelled; a charge already on the closed folio
/// or a late charge already settled becomes a late <b>credit</b> (the hotel owes the guest a refund) for the front desk.
/// Under the folio's row lock like the charge. When the charge has not reached Billing yet, the consumer fails and is
/// retried (the delivery event is processed first).
/// </summary>
internal sealed class OrderCancelledConsumer(BillingDbContext db, Features.Common.Folios folios, LateChargeLedger lateCharges, IIntegrationEventPublisher publisher, IClock clock)
    : IIntegrationEventHandler<OrderCancelled>
{
    public async Task HandleAsync(OrderCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || !integrationEvent.AfterCharge || integrationEvent.StayId is not { } stayId)
        {
            return;
        }

        var sourceType = OrderDeliveredConsumer.SourceType;
        var sourceId = integrationEvent.OrderId.ToString();
        var folio = await folios.LockForStayAsync(propertyId, stayId, cancellationToken)
            ?? throw new InvalidOperationException("The property has no settings; the room-service cancellation cannot be posted.");
        if (await db.LateCharges.AnyAsync(charge => charge.Kind == LateChargeKind.Credit && charge.SourceType == sourceType && charge.SourceId == sourceId, cancellationToken))
        {
            return; // already owed back
        }

        var reason = Describe(integrationEvent.Note);
        var charge = await db.Entries.SingleOrDefaultAsync(entry => entry.Type == EntryType.Charge && entry.SourceType == sourceType && entry.SourceId == sourceId, cancellationToken);
        if (charge is not null)
        {
            if (await db.Entries.AnyAsync(entry => entry.ReversesEntryId == charge.Id, cancellationToken))
            {
                return; // B1: already reversed (by this consumer or by the front desk)
            }

            if (folio.IsOpen)
            {
                var reversal = folio.Reverse(charge, charge.Amount, reason, await folios.BusinessDateAsync(propertyId, cancellationToken), null, clock.UtcNow);
                db.Entries.Add(reversal);
                await db.SaveChangesAsync(cancellationToken);
                await publisher.PublishAsync(
                    new EntryReversed(folio.Id, folio.StayId, charge.Id, reversal.Id, charge.Amount.Amount, charge.Amount.Currency, reason, false),
                    cancellationToken);
                await folios.ChangedAsync(folio, cancellationToken);
                return;
            }

            await CreditAsync(folio, charge.Amount, reason, integrationEvent.RoomNumber, sourceId, cancellationToken);
            return;
        }

        var late = await db.LateCharges.SingleOrDefaultAsync(candidate => candidate.Kind == LateChargeKind.Charge && candidate.SourceType == sourceType && candidate.SourceId == sourceId, cancellationToken)
            ?? throw new InvalidOperationException($"Room-service order {sourceId} was cancelled after delivery before its charge reached Billing; retried.");
        var resolution = await db.LateChargeResolutions.SingleOrDefaultAsync(candidate => candidate.LateChargeId == late.Id, cancellationToken);
        switch (resolution?.Outcome)
        {
            case null:
                await lateCharges.ResolveAsync(late, LateChargeResolution.Cancel(late, reason, await folios.BusinessDateAsync(propertyId, cancellationToken), clock.UtcNow), false, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                break;
            case LateChargeOutcome.Settled:
                await CreditAsync(folio, late.Amount, reason, late.RoomNumber, sourceId, cancellationToken);
                break;
            default:
                break; // written off or cancelled: the guest owes nothing and paid nothing
        }
    }

    private async Task CreditAsync(Folio folio, Money amount, string reason, string? roomNumber, string sourceId, CancellationToken cancellationToken)
    {
        await lateCharges.RecordAsync(folio, LateChargeKind.Credit, amount, reason, ChargeCategory.FoodAndBeverage, OrderDeliveredConsumer.SourceType, sourceId, roomNumber, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Describe(string? note)
    {
        var text = string.IsNullOrWhiteSpace(note) ? "Room service cancelled" : $"Room service cancelled: {note.Trim()}";
        return text.Length <= FolioEntry.DescriptionMaxLength ? text : text[..FolioEntry.DescriptionMaxLength];
    }
}
