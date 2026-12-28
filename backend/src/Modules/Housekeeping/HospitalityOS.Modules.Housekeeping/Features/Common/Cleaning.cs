using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Features.Common;

/// <summary>
/// Changes of the cleanliness dimension and new tasks, shared by the endpoints and the consumers: every change is saved
/// with its event in the caller's unit of work (E1).
/// </summary>
internal sealed class Cleaning(
    AutomationActor automation,
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier,
    IClock clock)
{
    /// <summary>
    /// Moves the room to <paramref name="target"/> (H2), creating its row when Housekeeping did not know the room yet.
    /// Publishes <c>room-cleanliness-changed</c> when the state changed. Throws on a forbidden transition.
    /// </summary>
    public async Task SetAsync(PropertyId propertyId, RoomId roomId, RoomCleanlinessState target, UserId? by, CancellationToken cancellationToken)
    {
        var room = db.Rooms.Local.FirstOrDefault(candidate => candidate.RoomId == roomId)
            ?? await db.Rooms.SingleOrDefaultAsync(candidate => candidate.RoomId == roomId, cancellationToken);
        bool changed;
        if (room is null)
        {
            db.Rooms.Add(RoomCleanliness.Create(tenant.RequireTenantId(), propertyId, roomId, target, by, clock.UtcNow));
            changed = true;
        }
        else
        {
            changed = room.MoveTo(target, by, clock.UtcNow);
        }

        if (changed)
        {
            await publisher.PublishAsync(new RoomCleanlinessChanged(roomId.Value, target.ToString(), await ReadyForArrivalAsync(propertyId, roomId, target, cancellationToken)), cancellationToken);
        }
    }

    /// <summary>
    /// The room just became ready for a guest expected today: <c>Inspected</c>, or <c>Clean</c> when the property does not
    /// require inspection (owner, 2026-12-15; F1 accepts both for check-in). Notifications tell the front desk (task 2.7).
    /// </summary>
    private async Task<bool> ReadyForArrivalAsync(PropertyId propertyId, RoomId roomId, RoomCleanlinessState state, CancellationToken cancellationToken)
    {
        if (state is not (RoomCleanlinessState.Clean or RoomCleanlinessState.Inspected))
        {
            return false;
        }

        if (state == RoomCleanlinessState.Clean && ((await setup.GetSettingsAsync(propertyId, cancellationToken))?.InspectionRequired ?? false))
        {
            return false;
        }

        return (await dates.ArrivalsTodayAsync(propertyId, [roomId], cancellationToken)).ContainsKey(roomId);
    }

    /// <summary>Whether H2 allows the room (unknown counts as dirty) to move to <paramref name="target"/>.</summary>
    public async Task<bool> CanSetAsync(RoomId roomId, RoomCleanlinessState target, CancellationToken cancellationToken)
    {
        var state = await db.Rooms.Where(room => room.RoomId == roomId).Select(room => (RoomCleanlinessState?)room.State).SingleOrDefaultAsync(cancellationToken);
        return RoomCleanliness.IsAllowed(state ?? RoomCleanlinessState.Dirty, target);
    }

    /// <summary>A new open task, due at the property's check-in time on its business date; publishes <c>cleaning-task-created</c>.</summary>
    public async Task<CleaningTask> CreateTaskAsync(
        PropertyId propertyId,
        RoomId roomId,
        CleaningTaskType type,
        bool vip,
        Guid? stayId,
        DateOnly businessDate,
        string? notes,
        CancellationToken cancellationToken,
        Guid? sourceRequestId = null,
        bool isDelivery = false,
        DateTimeOffset? dueBy = null)
    {
        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        var task = CleaningTask.Create(
            tenant.RequireTenantId(), propertyId, roomId, type, Priority.Of(type, vip), stayId, businessDate,
            dueBy ?? (settings is null ? null : DueBy(settings, businessDate)), notes, clock.UtcNow, sourceRequestId, isDelivery);
        task.MarkCreatedBy(automation.Origin); // task 5.5: also a task routed from a request an automation created
        db.Tasks.Add(task);
        await publisher.PublishAsync(new CleaningTaskCreated(task.Id, roomId.Value, type.ToString(), task.PriorityScore, task.SourceRequestId), cancellationToken);
        await notifier.NotifyDepartmentAsync(Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { taskId = task.Id, roomId = roomId.Value }), cancellationToken);
        return task;
    }

    private static DateTimeOffset DueBy(PropertySettingsInfo settings, DateOnly businessDate)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var local = businessDate.ToDateTime(settings.CheckInTime, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
