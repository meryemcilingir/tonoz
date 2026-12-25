using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Features;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Consumers;

// Task 3.3: the executing modules report back (modules.md §4) — a task or work order was created for a request, or
// finished it (S2: the SLA clock stops). Stays leaving a room end its privacy state. Idempotent: the inbox delivers each
// event once per consumer, and every change checks the request's state first.

/// <summary>Links a request to the work that carries it out and completes it when that work is done.</summary>
internal sealed class RequestProgress(GuestServicesDbContext db, RequestCompletion completion, RequestHints hints)
{
    public async Task LinkAsync(Guid? requestId, Guid entityId, CancellationToken cancellationToken)
    {
        if (requestId is null || await db.Requests.SingleOrDefaultAsync(row => row.Id == requestId, cancellationToken) is not { } request)
        {
            return;
        }

        request.LinkRoutedEntity(entityId);
        await db.SaveChangesAsync(cancellationToken);
        await hints.ChangedAsync(request, cancellationToken);
    }

    public async Task CompleteAsync(Guid? requestId, CancellationToken cancellationToken)
    {
        if (requestId is null || await db.Requests.SingleOrDefaultAsync(row => row.Id == requestId, cancellationToken) is not { } request)
        {
            return;
        }

        if (await completion.CompleteAsync(request, cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            await hints.ChangedAsync(request, cancellationToken);
        }
    }
}

internal sealed class CleaningTaskCreatedConsumer(RequestProgress progress) : IIntegrationEventHandler<CleaningTaskCreated>
{
    public Task HandleAsync(CleaningTaskCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return progress.LinkAsync(integrationEvent.SourceRequestId, integrationEvent.TaskId, cancellationToken);
    }
}

internal sealed class CleaningTaskCompletedConsumer(RequestProgress progress) : IIntegrationEventHandler<CleaningTaskCompleted>
{
    public Task HandleAsync(CleaningTaskCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return progress.CompleteAsync(integrationEvent.SourceRequestId, cancellationToken);
    }
}

internal sealed class WorkOrderCreatedConsumer(RequestProgress progress) : IIntegrationEventHandler<WorkOrderCreated>
{
    public Task HandleAsync(WorkOrderCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return progress.LinkAsync(integrationEvent.SourceRequestId, integrationEvent.WorkOrderId, cancellationToken);
    }
}

internal sealed class WorkOrderCompletedConsumer(RequestProgress progress) : IIntegrationEventHandler<WorkOrderCompleted>
{
    public Task HandleAsync(WorkOrderCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return progress.CompleteAsync(integrationEvent.SourceRequestId, cancellationToken);
    }
}

/// <summary>The early check-in guest has arrived: whatever the room's state, the request is fulfilled.</summary>
internal sealed class EarlyCheckInArrivedConsumer(GuestServicesDbContext db, RequestCompletion completion, RequestHints hints) : IIntegrationEventHandler<StayCheckedIn>
{
    public async Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var requests = await db.Requests
            .Where(row => row.ReservationId == integrationEvent.ReservationId && row.Category == RequestCategory.EarlyCheckIn
                && (row.Status == RequestStatus.Open || row.Status == RequestStatus.Routed || row.Status == RequestStatus.InProgress))
            .ToListAsync(cancellationToken);
        foreach (var request in requests)
        {
            await completion.CompleteAsync(request, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var request in requests)
        {
            await hints.ChangedAsync(request, cancellationToken);
        }
    }
}

/// <summary>A cancelled reservation needs no early room.</summary>
internal sealed class EarlyCheckInCancelledConsumer(GuestServicesDbContext db, IIntegrationEventPublisher publisher, RequestHints hints, IClock clock)
    : IIntegrationEventHandler<ReservationCancelled>
{
    public async Task HandleAsync(ReservationCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var requests = await db.Requests.Where(row => row.ReservationId == integrationEvent.ReservationId).ToListAsync(cancellationToken);
        await StayEnd.CancelAsync(db, publisher, hints, requests, clock.UtcNow, cancellationToken);
    }
}

/// <summary>
/// Check-out: the room's privacy state ends with the stay, and the stay's unfinished requests are cancelled (nobody is
/// there to receive them; Housekeeping drops request tasks that have not started).
/// </summary>
internal sealed class StayCheckedOutConsumer(GuestServicesDbContext db, PrivacyChanges privacy, IIntegrationEventPublisher publisher, RequestHints hints, IClock clock)
    : IIntegrationEventHandler<StayCheckedOut>
{
    public async Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        await StayEnd.ClearPrivacyAsync(db, privacy, propertyId, integrationEvent.RoomId, integrationEvent.StayId, cancellationToken);
        var requests = await db.Requests.Where(row => row.StayId == integrationEvent.StayId).ToListAsync(cancellationToken);
        await StayEnd.CancelAsync(db, publisher, hints, requests, clock.UtcNow, cancellationToken);
    }
}

/// <summary>A room move: the old room's privacy state ends (the guest sets it again in the new room).</summary>
internal sealed class StayRoomMovedConsumer(GuestServicesDbContext db, PrivacyChanges privacy) : IIntegrationEventHandler<StayRoomMoved>
{
    public async Task HandleAsync(StayRoomMoved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is { } propertyId)
        {
            await StayEnd.ClearPrivacyAsync(db, privacy, propertyId, integrationEvent.FromRoomId, integrationEvent.StayId, cancellationToken);
        }
    }
}

internal static class StayEnd
{
    /// <summary>Clears the room's privacy when it was set by this stay (or by nobody in particular).</summary>
    public static async Task ClearPrivacyAsync(GuestServicesDbContext db, PrivacyChanges privacy, PropertyId propertyId, Guid roomId, Guid stayId, CancellationToken cancellationToken)
    {
        var row = await db.Privacy.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.RoomId == roomId, cancellationToken);
        if (row is not null && row.State != PrivacyState.None && (row.StayId is null || row.StayId == stayId))
        {
            await privacy.SetAsync(propertyId, roomId, PrivacyState.None, stayId, null, cancellationToken);
        }
    }

    public static async Task CancelAsync(
        GuestServicesDbContext db, IIntegrationEventPublisher publisher, RequestHints hints, IReadOnlyList<ServiceRequest> requests, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cancelled = requests.Where(request => request.Cancel(now)).ToList();
        if (cancelled.Count == 0)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var request in cancelled)
        {
            await publisher.PublishAsync(new ServiceRequestCancelled(request.Id, request.Department.ToText(), request.Category.ToString()), cancellationToken);
            await hints.ChangedAsync(request, cancellationToken);
        }
    }
}

/// <summary>
/// An early check-in is fulfilled when its room is ready for the arrival (<c>ReadyForArrival</c>: inspected, or clean
/// without required inspection, with the guest expected today). The room is the one the reservation's line holds now
/// (query to Reservations, owner 2026-12-25); check-in completes it too (<see cref="EarlyCheckInArrivedConsumer"/>).
/// </summary>
internal sealed class EarlyCheckInRoomReadyConsumer(
    GuestServicesDbContext db,
    HospitalityOS.Modules.Reservations.Contracts.IReservationsApi reservations,
    RequestCompletion completion,
    RequestHints hints) : IIntegrationEventHandler<RoomCleanlinessChanged>
{
    public async Task HandleAsync(RoomCleanlinessChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (!integrationEvent.ReadyForArrival)
        {
            return;
        }

        var open = await db.Requests
            .Where(row => row.Category == RequestCategory.EarlyCheckIn && row.ReservationId != null
                && (row.Status == RequestStatus.Open || row.Status == RequestStatus.Routed || row.Status == RequestStatus.InProgress))
            .ToListAsync(cancellationToken);
        var completed = new List<ServiceRequest>();
        foreach (var request in open)
        {
            var arrival = await reservations.GetArrivalAsync(new HospitalityOS.Modules.Reservations.Contracts.ReservationId(request.ReservationId!.Value), cancellationToken);
            if (arrival is not null && arrival.Lines.Any(line => line.RoomId?.Value == integrationEvent.RoomId) && await completion.CompleteAsync(request, cancellationToken))
            {
                completed.Add(request);
            }
        }

        if (completed.Count == 0)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var request in completed)
        {
            await hints.ChangedAsync(request, cancellationToken);
        }
    }
}
