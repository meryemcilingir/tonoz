using System.Globalization;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Features;

namespace HospitalityOS.Modules.Notifications.Consumers;

/// <summary>Task 3.4: a stock item reached its threshold — whoever manages stock (FBM, GM).</summary>
internal sealed class StockLowConsumer(Notifier notifier) : IIntegrationEventHandler<StockLow>
{
    public Task HandleAsync(StockLow integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Stock.Manage,
            NotificationKinds.StockLow,
            "warning",
            new() { ["item"] = integrationEvent.Name, ["count"] = integrationEvent.Quantity.ToString(CultureInfo.InvariantCulture) },
            "/kitchen",
            cancellationToken);
    }
}

/// <summary>
/// Task 3.4 (ADR-0027 §5): an order cancelled after preparation started because the guest checked out is an unbilled loss
/// — the F&amp;B manager (menu.manage) is told. Earlier cancellations cost nothing and tell nobody.
/// </summary>
internal sealed class DiningLossConsumer(Notifier notifier) : IIntegrationEventHandler<OrderCancelled>
{
    public Task HandleAsync(OrderCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        // A delivered order cancelled by the F&amp;B manager (task 3.5) is their own decision: nobody else is told.
        if (!integrationEvent.UnbilledLoss || integrationEvent.Reason == "AfterDelivery")
        {
            return Task.CompletedTask;
        }

        return notifier.ToPermissionAsync(
            context,
            Permissions.Menu.Manage,
            NotificationKinds.DiningLoss,
            "warning",
            new()
            {
                ["room"] = integrationEvent.RoomNumber ?? string.Empty,
                ["amount"] = integrationEvent.LossAmount.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = integrationEvent.Currency,
            },
            "/kitchen",
            cancellationToken);
    }
}
