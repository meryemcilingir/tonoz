using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Features;
using HospitalityOS.Modules.Dining.Infrastructure;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Guests.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Consumers;

// Dining's reactions (modules.md §4). Idempotent: the inbox delivers each event once per consumer, and every handler acts
// only on orders still in the state it changes.

/// <summary>
/// Check-out with open orders (ADR-0027 §5, owner 2026-12-25): every open order of the stay is cancelled (<c>GuestDeparted</c>)
/// — before preparation with its stock returned, later as an unbilled loss the F&amp;B manager sees. Nothing is charged.
/// </summary>
internal sealed class StayCheckedOutConsumer(DiningDbContext db, OrderEnding ending, IClock clock) : IIntegrationEventHandler<StayCheckedOut>
{
    public async Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var open = await db.Orders
            .Where(order => order.StayId == integrationEvent.StayId
                && (order.Status == OrderStatus.Placed || order.Status == OrderStatus.Accepted || order.Status == OrderStatus.Preparing
                    || order.Status == OrderStatus.Ready || order.Status == OrderStatus.PickedUp))
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        foreach (var order in open)
        {
            await ending.CancelAsync(order, OrderEndReason.GuestDeparted, now, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var order in open)
        {
            await ending.HintAsync(order, cancellationToken);
        }
    }
}

/// <summary>The guest's erasure (rule GU, ADR-0025): the allergy snapshot leaves every order of the guest's reservations at once.</summary>
internal sealed class GuestDataErasedConsumer(DiningDbContext db, IClock clock) : IIntegrationEventHandler<GuestDataErased>
{
    public async Task HandleAsync(GuestDataErased integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var reservations = integrationEvent.ReservationIds.ToList();
        var now = clock.UtcNow;
        await db.Orders
            .Where(order => order.ReservationId != null && reservations.Contains(order.ReservationId.Value) && order.AllergySnapshot != null)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.AllergySnapshot, (string?)null).SetProperty(order => order.AllergySnapshotClearedAt, now), cancellationToken);
    }
}
