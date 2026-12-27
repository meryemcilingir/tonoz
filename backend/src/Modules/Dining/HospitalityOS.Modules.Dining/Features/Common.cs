using System.Text.Json;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Dining.Contracts;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Infrastructure;
using HospitalityOS.Modules.Guests.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Features;

internal static class DiningErrors
{
    public static readonly Error OrderNotFound = Error.NotFound("dining.order_not_found", "The order was not found.");

    public static readonly Error OutletNotFound = Error.NotFound("dining.outlet_not_found", "The outlet was not found.");

    public static readonly Error ItemNotFound = Error.NotFound("dining.item_not_found", "The menu item was not found.");

    public static readonly Error StockItemNotFound = Error.NotFound("dining.stock_item_not_found", "The stock item was not found.");

    public static readonly Error TicketNotFound = Error.NotFound("dining.ticket_not_found", "The kitchen ticket was not found.");

    /// <summary>D2: an item is switched off or no longer on this outlet's menu. The guest app reloads the menu and shows which.</summary>
    public static readonly Error ItemUnavailable = Error.BusinessRule("dining.item_unavailable", "An item of the order is not available right now.");

    /// <summary>D2: not enough stock left (another order took the last portion).</summary>
    /// <summary>The concierge's order names dishes of more than one outlet (one order is cooked and delivered by one outlet).</summary>
    public static readonly Error MixedOutlets = Error.BusinessRule("dining.mixed_outlets", "These dishes come from different kitchens; order them separately.");

    public static readonly Error SoldOut = Error.BusinessRule("dining.sold_out", "An item of the order has just sold out.");

    /// <summary>D4: the step does not follow from the order's (or ticket's) current state.</summary>
    public static readonly Error InvalidTransition = Error.BusinessRule("dining.invalid_order_transition", "The order cannot change to this state now.");

    public static readonly Error Concurrent = Error.Conflict("dining.order_changed", "The order was changed by someone else. Reload and try again.");

    public static readonly Error StayNotInHouse = Error.Unauthorized("guest.access_ended", "Your guest access has ended.");

    /// <summary>B5: room-service orders are charged to the room, so they need a guest in house.</summary>
    public static readonly Error NoStayInRoom = Error.BusinessRule("dining.no_stay_in_room", "No guest is staying in this room.");
}

/// <summary>Realtime hints after a change (realtime.md §1): the dining group (KDS, runners) and the order's guest.</summary>
internal sealed class OrderHints(IRealtimeNotifier notifier)
{
    public async Task ChangedAsync(Order order, CancellationToken cancellationToken)
    {
        var message = new RealtimeMessage(DiningMessageTypes.OrdersChanged, new { orderId = order.Id, status = order.Status.ToString() });
        await notifier.NotifyDepartmentAsync(Department.Dining, message, cancellationToken);
        if (order.StayId is { } stayId)
        {
            await notifier.NotifyStayAsync(stayId, message, cancellationToken);
        }
    }

    public Task MenuChangedAsync(CancellationToken cancellationToken) =>
        notifier.NotifyPropertyAsync(new RealtimeMessage(DiningMessageTypes.MenuChanged, new { }), cancellationToken);
}

/// <summary>
/// Stock (D2, ADR-0027 §1). <see cref="ReserveAsync"/> decrements with one conditional statement per item: the row lock
/// serialises concurrent orders, a statement that finds too little changes nothing, and the check constraint refuses a
/// negative quantity in any case. <c>stock-low</c> is published once when an item reaches its threshold.
/// </summary>
internal sealed class StockLedger(DiningDbContext db, IIntegrationEventPublisher publisher)
{
    /// <summary>Reserves every quantity; false (nothing must be committed) when one item has too little left.</summary>
    public async Task<bool> ReserveAsync(IReadOnlyDictionary<Guid, int> quantities, CancellationToken cancellationToken)
    {
        // A fixed order of the rows: two orders for the same items never wait on each other in a cycle (no deadlock).
        foreach (var (stockItemId, quantity) in quantities.OrderBy(entry => entry.Key))
        {
            var changed = await db.Database.ExecuteSqlAsync(
                $"UPDATE dining.stock_items SET quantity_on_hand = quantity_on_hand - {quantity} WHERE id = {stockItemId} AND quantity_on_hand >= {quantity}",
                cancellationToken);
            if (changed != 1)
            {
                return false;
            }

            var flagged = await db.Database.ExecuteSqlAsync(
                $"UPDATE dining.stock_items SET low_signalled = true WHERE id = {stockItemId} AND quantity_on_hand <= low_threshold AND NOT low_signalled",
                cancellationToken);
            if (flagged == 1)
            {
                var row = await db.Stock.AsNoTracking().Where(item => item.Id == stockItemId).Select(item => new { item.Name, item.QuantityOnHand, item.LowThreshold }).SingleAsync(cancellationToken);
                await publisher.PublishAsync(new StockLow(stockItemId, row.Name, row.QuantityOnHand, row.LowThreshold), cancellationToken);
            }
        }

        return true;
    }

    /// <summary>Gives the order's reserved quantities back (rejected or cancelled before preparation).</summary>
    public async Task ReturnAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var quantities = await db.Lines.AsNoTracking()
            .Where(line => line.OrderId == orderId && line.StockItemId != null)
            .GroupBy(line => line.StockItemId!.Value)
            .Select(group => new { StockItemId = group.Key, Quantity = group.Sum(line => line.Quantity) })
            .ToListAsync(cancellationToken);
        foreach (var entry in quantities.OrderBy(entry => entry.StockItemId))
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE dining.stock_items SET quantity_on_hand = quantity_on_hand + {entry.Quantity}, low_signalled = (quantity_on_hand + {entry.Quantity} <= low_threshold) AND low_signalled WHERE id = {entry.StockItemId}",
                cancellationToken);
        }
    }

}

/// <summary>The allergy snapshot of an order (ADR-0027 §2): every food allergy in full, coded or not, and dietary needs.</summary>
internal static class AllergySnapshots
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public static string? From(FoodNeeds needs) =>
        needs.Allergies.Count == 0 && needs.Dietary.Count == 0
            ? null
            : JsonSerializer.Serialize(new Snapshot([.. needs.Allergies.Select(allergy => new SnapshotAllergy(allergy.Allergen ?? allergy.HintCode, allergy.Text))], [.. needs.Dietary]), _json);

    public static Snapshot? Read(string? json) => json is null ? null : JsonSerializer.Deserialize<Snapshot>(json, _json);

    internal sealed record Snapshot(IReadOnlyList<SnapshotAllergy> Allergies, IReadOnlyList<string> Dietary);

    internal sealed record SnapshotAllergy(string? Allergen, string Text);
}

/// <summary>Ends orders: the order changes state, its tickets are void, stock returns when it should, events and hints follow.</summary>
internal sealed class OrderEnding(DiningDbContext db, StockLedger stock, IIntegrationEventPublisher publisher, OrderHints hints)
{
    public async Task<bool> RejectAsync(Order order, OrderEndReason reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!order.Reject(reason, now))
        {
            return false;
        }

        await stock.ReturnAsync(order.Id, cancellationToken);
        await VoidTicketsAsync(order.Id, cancellationToken);
        await publisher.PublishAsync(new OrderStatusChanged(order.Id, order.StayId, order.Status.ToString(), reason.ToString()), cancellationToken);
        return true;
    }

    public async Task<bool> CancelAsync(Order order, OrderEndReason reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var returnsStock = order.ReturnsStock;
        if (!order.Cancel(reason, now))
        {
            return false;
        }

        if (returnsStock)
        {
            await stock.ReturnAsync(order.Id, cancellationToken);
        }

        await VoidTicketsAsync(order.Id, cancellationToken);
        await publisher.PublishAsync(
            new OrderCancelled(order.Id, order.StayId, reason.ToString(), order.UnbilledLoss, order.UnbilledLoss ? order.Total.Amount : 0m, order.Total.Currency, order.RoomNumber, false),
            cancellationToken);
        return true;
    }

    public Task HintAsync(Order order, CancellationToken cancellationToken) => hints.ChangedAsync(order, cancellationToken);

    private async Task VoidTicketsAsync(Guid orderId, CancellationToken cancellationToken)
    {
        foreach (var ticket in await db.Tickets.Where(ticket => ticket.OrderId == orderId).ToListAsync(cancellationToken))
        {
            ticket.Void();
        }
    }
}

/// <summary>Dining's view of the property's business date: FrontDesk's, else the property's local date.</summary>
internal sealed class DiningDates(FrontDesk.Contracts.IFrontDeskApi frontDesk, PropertySetup.Contracts.IPropertySetupApi setup, IClock clock)
{
    public async Task<DateOnly> TodayAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        if (await frontDesk.GetBusinessDateAsync(cancellationToken) is { } date)
        {
            return date;
        }

        var zone = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.TimeZoneId ?? "UTC";
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
    }
}
