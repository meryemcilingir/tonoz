using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Features.Common;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Consumers;

// Task 3.3: Housekeeping's reactions to GuestServices (modules.md §4). Idempotent: the inbox delivers each event once per
// consumer, and every handler checks the current state (an active task for the request, the stored privacy state).

/// <summary>
/// A request routed to Housekeeping: a <c>Request</c> task for the guest's room with the request's text as notes, linked by
/// <c>SourceRequestId</c> (its completion closes the request, S2). An early check-in instead records the lines whose
/// room gets the early check-in bonus (see <see cref="Priority.EarlyCheckInBonus"/>).
/// </summary>
internal sealed class ServiceRequestRoutedConsumer(HousekeepingDbContext db, Cleaning cleaning, HousekeepingDates dates, IRealtimeNotifier notifier)
    : IIntegrationEventHandler<ServiceRequestRouted>
{
    public async Task HandleAsync(ServiceRequestRouted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (integrationEvent.Department != RequestDepartments.Housekeeping || context.PropertyId is not { } propertyId)
        {
            return;
        }

        if (integrationEvent.Category == RequestCategoryCodes.EarlyCheckIn)
        {
            if (integrationEvent.RequestedFor is not { } requestedFor)
            {
                return;
            }

            var known = await db.EarlyCheckIns.Where(early => early.RequestId == integrationEvent.RequestId).Select(early => early.LineId).ToListAsync(cancellationToken);
            foreach (var lineId in integrationEvent.ReservationLineIds.Except(known))
            {
                db.EarlyCheckIns.Add(EarlyCheckIn.Create(context.TenantId, propertyId, integrationEvent.RequestId, lineId, requestedFor));
            }

            await db.SaveChangesAsync(cancellationToken);
            await notifier.NotifyDepartmentAsync(Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { requestId = integrationEvent.RequestId }), cancellationToken);
            return;
        }

        if (integrationEvent.RoomId is not { } room
            || await db.Tasks.AnyAsync(
                task => task.SourceRequestId == integrationEvent.RequestId
                    && (task.Status == CleaningTaskStatus.Open || task.Status == CleaningTaskStatus.Assigned || task.Status == CleaningTaskStatus.InProgress),
                cancellationToken)
            || await dates.TodayAsync(propertyId, cancellationToken) is not { } today)
        {
            return;
        }

        var vip = await db.InHouseStays.AnyAsync(stay => stay.StayId == integrationEvent.StayId && stay.Vip, cancellationToken);
        var notes = integrationEvent.Description is { Length: > 0 } text
            ? text[..Math.Min(text.Length, CleaningTask.NotesMaxLength)]
            : null;
        await cleaning.CreateTaskAsync(
            propertyId, new RoomId(room), CleaningTaskType.Request, vip, integrationEvent.StayId, today, notes, cancellationToken, integrationEvent.RequestId,
            // Bringing towels or amenities is not cleaning: the room's cleanliness stays (H2 note, owner 2026-12-25).
            isDelivery: integrationEvent.Category is RequestCategoryCodes.Towels or RequestCategoryCodes.Amenities);
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>The request was cancelled: its task is dropped unless already started; an early check-in loses its bonus.</summary>
internal sealed class ServiceRequestCancelledConsumer(HousekeepingDbContext db, IRealtimeNotifier notifier) : IIntegrationEventHandler<ServiceRequestCancelled>
{
    public async Task HandleAsync(ServiceRequestCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (integrationEvent.Department != RequestDepartments.Housekeeping)
        {
            return;
        }

        var changed = await db.EarlyCheckIns.Where(early => early.RequestId == integrationEvent.RequestId).ExecuteDeleteAsync(cancellationToken) > 0;
        foreach (var task in await db.Tasks.Where(task => task.SourceRequestId == integrationEvent.RequestId).ToListAsync(cancellationToken))
        {
            changed |= task.CancelIfNotStarted();
        }

        await db.SaveChangesAsync(cancellationToken);
        if (changed)
        {
            await notifier.NotifyDepartmentAsync(Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { requestId = integrationEvent.RequestId }), cancellationToken);
        }
    }
}

/// <summary>
/// The privacy dimension changed (H4, owner 2026-12-25). Do Not Disturb defers the room's stayovers that have not
/// started (<c>cleaning-task-deferred</c>, reason DND); a started task continues and the housekeeper sees DND live.
/// DND ending (None or Make Up Room) resumes the deferred tasks — open again, with the same housekeeper. Make Up Room
/// raises the room's priority, and creates a request task when the room has no unfinished task.
/// </summary>
internal sealed class RoomPrivacyChangedConsumer(
    HousekeepingDbContext db,
    Cleaning cleaning,
    HousekeepingDates dates,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier,
    IClock clock) : IIntegrationEventHandler<RoomPrivacyChanged>
{
    public async Task HandleAsync(RoomPrivacyChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || !Enum.TryParse<RoomPrivacyState>(integrationEvent.State, out var state))
        {
            return;
        }

        var roomId = new RoomId(integrationEvent.RoomId);
        var copy = await db.Privacy.SingleOrDefaultAsync(row => row.RoomId == roomId, cancellationToken);
        if (copy is null)
        {
            copy = RoomPrivacyCopy.Create(context.TenantId, propertyId, roomId);
            db.Privacy.Add(copy);
        }

        copy.Set(state, clock.UtcNow);
        var tasks = await db.Tasks
            .Where(task => task.RoomId == roomId
                && (task.Status == CleaningTaskStatus.Open || task.Status == CleaningTaskStatus.Assigned
                    || task.Status == CleaningTaskStatus.InProgress || task.Status == CleaningTaskStatus.Deferred))
            .ToListAsync(cancellationToken);

        var deferred = new List<CleaningTask>();
        if (state == RoomPrivacyState.DoNotDisturb)
        {
            deferred.AddRange(tasks.Where(task => task.DeferForDoNotDisturb()));
        }
        else
        {
            foreach (var task in tasks)
            {
                task.Resume();
            }

            if (state == RoomPrivacyState.MakeUpRoom && tasks.Count == 0 && await dates.TodayAsync(propertyId, cancellationToken) is { } today)
            {
                var vip = await db.InHouseStays.AnyAsync(stay => stay.StayId == integrationEvent.StayId && stay.Vip, cancellationToken);
                await cleaning.CreateTaskAsync(propertyId, roomId, CleaningTaskType.Request, vip, integrationEvent.StayId, today, null, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var task in deferred)
        {
            await publisher.PublishAsync(new CleaningTaskDeferred(task.Id, task.RoomId.Value, CleaningTaskDeferred.DoNotDisturb), cancellationToken);
        }

        await notifier.NotifyDepartmentAsync(Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { roomId = roomId.Value }), cancellationToken);
    }
}
