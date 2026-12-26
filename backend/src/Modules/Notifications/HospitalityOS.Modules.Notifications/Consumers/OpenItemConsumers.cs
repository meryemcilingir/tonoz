using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Features;
using HospitalityOS.Modules.Notifications.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Notifications.Consumers;

// Task 3.9 (ADR-0031): the open items a shift hands over, kept from the events of GuestServices, Dining, Billing and
// Maintenance — asynchronous only, no new synchronous dependency. Inbox: each event once; within one module's outbox the
// order is kept, so a closing event never arrives before its opening one.

/// <summary>Opens, closes and reopens <see cref="OpenItem"/> rows; idempotent (one row per kind and source).</summary>
internal sealed class OpenItems(NotificationsDbContext db, Notifier notifier)
{
    public async Task OpenAsync(IntegrationEventContext context, OpenItemKind kind, Guid sourceId, Guid? roomId, string? roomNumber, string? detail, decimal? amount, string? currency, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || await db.OpenItems.AnyAsync(item => item.Kind == kind && item.SourceId == sourceId, cancellationToken))
        {
            return;
        }

        var number = roomNumber ?? await notifier.RoomNumberAsync(propertyId, roomId, cancellationToken);
        db.OpenItems.Add(OpenItem.Open(context.TenantId, propertyId, kind, sourceId, number, detail, amount, currency, context.OccurredAt));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task CloseAsync(IntegrationEventContext context, OpenItemKind kind, Guid sourceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var item = await db.OpenItems.SingleOrDefaultAsync(candidate => candidate.Kind == kind && candidate.SourceId == sourceId, cancellationToken);
        if (item is null)
        {
            return; // opened before task 3.9 existed: nothing to close
        }

        item.Close(context.OccurredAt);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ReopenAsync(OpenItemKind kind, Guid sourceId, CancellationToken cancellationToken)
    {
        var item = await db.OpenItems.SingleOrDefaultAsync(candidate => candidate.Kind == kind && candidate.SourceId == sourceId, cancellationToken);
        if (item is not null)
        {
            item.Reopen();
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

internal sealed class RequestOpenedConsumer(OpenItems items) : IIntegrationEventHandler<ServiceRequestCreated>
{
    public Task HandleAsync(ServiceRequestCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.OpenAsync(context, OpenItemKind.Request, integrationEvent.RequestId, integrationEvent.RoomId, null, integrationEvent.Category, null, null, cancellationToken);
    }
}

internal sealed class RequestCompletedConsumer(OpenItems items) : IIntegrationEventHandler<ServiceRequestCompleted>
{
    public Task HandleAsync(ServiceRequestCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.CloseAsync(context, OpenItemKind.Request, integrationEvent.RequestId, cancellationToken);
    }
}

internal sealed class RequestCancelledConsumer(OpenItems items) : IIntegrationEventHandler<ServiceRequestCancelled>
{
    public Task HandleAsync(ServiceRequestCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.CloseAsync(context, OpenItemKind.Request, integrationEvent.RequestId, cancellationToken);
    }
}

internal sealed class RequestReopenedConsumer(OpenItems items) : IIntegrationEventHandler<ServiceRequestReopened>
{
    public Task HandleAsync(ServiceRequestReopened integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.ReopenAsync(OpenItemKind.Request, integrationEvent.RequestId, cancellationToken);
    }
}

internal sealed class OrderOpenedConsumer(OpenItems items) : IIntegrationEventHandler<OrderPlaced>
{
    public Task HandleAsync(OrderPlaced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.OpenAsync(context, OpenItemKind.Order, integrationEvent.OrderId, integrationEvent.RoomId, null, null, integrationEvent.Total, integrationEvent.Currency, cancellationToken);
    }
}

internal sealed class OrderDeliveredConsumer(OpenItems items) : IIntegrationEventHandler<OrderDelivered>
{
    public Task HandleAsync(OrderDelivered integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.CloseAsync(context, OpenItemKind.Order, integrationEvent.OrderId, cancellationToken);
    }
}

internal sealed class OrderEndedConsumer(OpenItems items) : IIntegrationEventHandler<OrderCancelled>
{
    public Task HandleAsync(OrderCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.CloseAsync(context, OpenItemKind.Order, integrationEvent.OrderId, cancellationToken);
    }
}

/// <summary>A rejected order (by the kitchen, or not accepted in time) is finished too.</summary>
internal sealed class OrderRejectedConsumer(OpenItems items) : IIntegrationEventHandler<OrderStatusChanged>
{
    public Task HandleAsync(OrderStatusChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return integrationEvent.Status == "Rejected"
            ? items.CloseAsync(context, OpenItemKind.Order, integrationEvent.OrderId, cancellationToken)
            : Task.CompletedTask;
    }
}

internal sealed class LateChargeOpenedConsumer(OpenItems items) : IIntegrationEventHandler<LateChargeRecorded>
{
    public Task HandleAsync(LateChargeRecorded integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var amount = integrationEvent.Kind == "Credit" ? -integrationEvent.Amount : integrationEvent.Amount;
        return items.OpenAsync(context, OpenItemKind.LateCharge, integrationEvent.LateChargeId, null, integrationEvent.RoomNumber, integrationEvent.Category, amount, integrationEvent.Currency, cancellationToken);
    }
}

internal sealed class LateChargeResolvedConsumer(OpenItems items) : IIntegrationEventHandler<LateChargeResolved>
{
    public Task HandleAsync(LateChargeResolved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.CloseAsync(context, OpenItemKind.LateCharge, integrationEvent.LateChargeId, cancellationToken);
    }
}

internal sealed class WorkOrderOpenedConsumer(OpenItems items) : IIntegrationEventHandler<WorkOrderCreated>
{
    public Task HandleAsync(WorkOrderCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.OpenAsync(context, OpenItemKind.WorkOrder, integrationEvent.WorkOrderId, integrationEvent.RoomId, null, integrationEvent.Priority, null, null, cancellationToken);
    }
}

internal sealed class WorkOrderClosedConsumer(OpenItems items) : IIntegrationEventHandler<WorkOrderCompleted>
{
    public Task HandleAsync(WorkOrderCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return items.CloseAsync(context, OpenItemKind.WorkOrder, integrationEvent.WorkOrderId, cancellationToken);
    }
}
