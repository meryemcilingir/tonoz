using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Features.WorkOrders;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Maintenance.Consumers;

/// <summary>
/// Task 3.3 (modules.md §4): a guest request routed to Maintenance becomes a work order for the guest's room, linked by
/// <c>SourceRequestId</c> — its completion closes the request (S2). Category <c>Other</c> (the supervisor recategorises),
/// the request's priority. Idempotent: the inbox delivers the event once, and a request with an unfinished work order gets
/// no second one (a reopened request gets a new one).
/// </summary>
internal sealed class ServiceRequestRoutedConsumer(
    AutomationActor automation, MaintenanceDbContext db, IIntegrationEventPublisher publisher, IRealtimeNotifier notifier, IClock clock)
    : IIntegrationEventHandler<ServiceRequestRouted>
{
    public async Task HandleAsync(ServiceRequestRouted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (integrationEvent.Department != RequestDepartments.Maintenance
            || context.PropertyId is not { } propertyId
            || await db.WorkOrders.AnyAsync(
                order => order.SourceRequestId == integrationEvent.RequestId && order.Status != WorkOrderStatus.Completed && order.Status != WorkOrderStatus.Cancelled,
                cancellationToken))
        {
            return;
        }

        var priority = Enum.TryParse<WorkOrderPriority>(integrationEvent.Priority, out var parsed) ? parsed : WorkOrderPriority.Normal;
        var description = integrationEvent.Description is { Length: > 0 } text ? text[..Math.Min(text.Length, WorkOrder.TextMaxLength)] : integrationEvent.Category;
        var room = integrationEvent.RoomId is { } id ? new RoomId(id) : (RoomId?)null;
        var order = WorkOrder.Report(context.TenantId, propertyId, room, null, WorkOrderCategory.Other, priority, description, null, clock.UtcNow, integrationEvent.RequestId);
        order.MarkCreatedBy(automation.Origin); // task 5.5: routed from a request an automation created
        db.WorkOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(new WorkOrderCreated(order.Id, room?.Value, order.Category.ToString(), order.Priority.ToString(), integrationEvent.RequestId), cancellationToken);
        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
    }
}
