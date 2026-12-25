using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Features.Common;
using HospitalityOS.Modules.Billing.Infrastructure;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Consumers;

/// <summary>
/// D3: a delivered room-service order is charged to the stay's folio — on Billing's current business date (a closed day
/// never receives entries), with the business date the order was placed on in the description (ADR-0027 §4). B3: once per
/// order (source <c>DiningOrder</c> / order id).
/// </summary>
internal sealed class OrderDeliveredConsumer(BillingDbContext db, Folios folios, IIntegrationEventPublisher publisher, IClock clock)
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

        var sourceId = integrationEvent.OrderId.ToString();
        if (await db.Entries.AnyAsync(entry => entry.SourceType == SourceType && entry.SourceId == sourceId, cancellationToken))
        {
            return; // B3: already posted
        }

        var folio = await folios.EnsureForStayAsync(propertyId, integrationEvent.StayId, cancellationToken)
            ?? throw new InvalidOperationException("The property has no settings; the room-service charge cannot be posted.");
        if (!folio.IsOpen)
        {
            throw new InvalidOperationException($"The folio of stay {integrationEvent.StayId} is closed; room-service charge {sourceId} needs attention.");
        }

        var amount = Money.Of(integrationEvent.Total, integrationEvent.Currency);
        var businessDate = await folios.BusinessDateAsync(propertyId, cancellationToken);
        var description = $"Room service {integrationEvent.BusinessDate:O}";
        var entry = folio.PostCharge(amount, description, ChargeCategory.FoodAndBeverage, SourceType, sourceId, businessDate, null, clock.UtcNow);
        db.Entries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(
            new ChargePosted(folio.Id, folio.StayId, entry.Id, amount.Amount, amount.Currency, nameof(ChargeCategory.FoodAndBeverage), SourceType, sourceId),
            cancellationToken);
    }
}
