using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Features.Common;
using HospitalityOS.Modules.Billing.Infrastructure;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Consumers;

/// <summary>
/// F9 step 3 → the night's room charge on the stay's folio. B3: posted at most once per (stay, business date) — an
/// existing entry is skipped, and the unique source index refuses a concurrent duplicate. A folio not opened yet is opened.
/// </summary>
internal sealed class RoomChargeDueConsumer(BillingDbContext db, Folios folios, IIntegrationEventPublisher publisher, IClock clock)
    : IIntegrationEventHandler<RoomChargeDue>
{
    public const string SourceType = "RoomCharge";

    public async Task HandleAsync(RoomChargeDue integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var sourceId = $"{integrationEvent.StayId}:{integrationEvent.BusinessDate:O}";
        if (await db.Entries.AnyAsync(entry => entry.SourceType == SourceType && entry.SourceId == sourceId, cancellationToken))
        {
            return; // B3: already posted
        }

        var folio = await folios.EnsureForStayAsync(propertyId, integrationEvent.StayId, cancellationToken)
            ?? throw new InvalidOperationException("The property has no settings; the room charge cannot be posted.");
        if (!folio.IsOpen)
        {
            throw new InvalidOperationException($"The folio of stay {integrationEvent.StayId} is closed; room charge {sourceId} needs attention.");
        }

        var amount = Money.Of(integrationEvent.Amount, integrationEvent.Currency);
        var entry = folio.PostCharge(amount, $"Room {integrationEvent.RatePlan} {integrationEvent.BusinessDate:O}", ChargeCategory.Room, SourceType, sourceId, integrationEvent.BusinessDate, null, clock.UtcNow);
        db.Entries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(
            new ChargePosted(folio.Id, folio.StayId, entry.Id, amount.Amount, amount.Currency, nameof(ChargeCategory.Room), SourceType, sourceId),
            cancellationToken);
    }
}

/// <summary>Keeps Billing's local business date (F8: only forward), from the first business day on.</summary>
internal sealed class BusinessDateAdvancedConsumer(BillingDbContext db)
    : IIntegrationEventHandler<BusinessDateAdvanced>, IIntegrationEventHandler<BusinessDayStarted>
{
    public Task HandleAsync(BusinessDateAdvanced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return KeepAsync(integrationEvent.NewBusinessDate, context, cancellationToken);
    }

    public Task HandleAsync(BusinessDayStarted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return KeepAsync(integrationEvent.BusinessDate, context, cancellationToken);
    }

    private async Task KeepAsync(DateOnly date, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var copy = await db.BusinessDates.SingleOrDefaultAsync(candidate => candidate.PropertyId == propertyId, cancellationToken);
        if (copy is null)
        {
            db.BusinessDates.Add(BillingBusinessDate.Create(context.TenantId, propertyId, date));
        }
        else
        {
            copy.MoveTo(date);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
