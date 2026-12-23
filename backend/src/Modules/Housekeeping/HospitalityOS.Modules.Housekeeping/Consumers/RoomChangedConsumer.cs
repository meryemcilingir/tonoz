using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Features.Common;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Consumers;

/// <summary>
/// A new room starts <c>Clean</c> (owner, 2026-12-13); later changes of a known room leave its cleanliness alone. A
/// deactivated room (ADR-0021) has its unfinished tasks cancelled, each with an audited <see cref="TaskCancellation"/>
/// ("room deactivated"), and the lists get the hint. Idempotent: a redelivery finds nothing left to cancel.
/// </summary>
internal sealed class RoomChangedConsumer(HousekeepingDbContext db, Cleaning cleaning, IRealtimeNotifier notifier, IClock clock) : IIntegrationEventHandler<RoomChanged>
{
    public async Task HandleAsync(RoomChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var roomId = new RoomId(integrationEvent.RoomId);
        if (!integrationEvent.IsActive)
        {
            await CancelTasksAsync(roomId, cancellationToken);
            return;
        }

        if (await db.Rooms.AnyAsync(room => room.RoomId == roomId, cancellationToken))
        {
            return;
        }

        await cleaning.SetAsync(propertyId, roomId, RoomCleanlinessState.Clean, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task CancelTasksAsync(RoomId roomId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var cancelled = 0;
        foreach (var task in await db.Tasks.Where(task => task.RoomId == roomId).ToListAsync(cancellationToken))
        {
            if (task.CancelForInactiveRoom() is { } previous)
            {
                db.TaskCancellations.Add(TaskCancellation.Record(task, previous, TaskCancellation.RoomDeactivated, now));
                cancelled++;
            }
        }

        if (cancelled == 0)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyDepartmentAsync(
            Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { roomId = roomId.Value }), cancellationToken);
    }
}
