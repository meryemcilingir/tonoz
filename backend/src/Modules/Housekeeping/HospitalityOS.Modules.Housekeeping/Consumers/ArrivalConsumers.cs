using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Features.Tasks;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Consumers;

// Local copy of the rooms that expect a guest (task 2.2): the arrival priority of the task lists and "ready for the
// arrival" on cleanliness changes. Idempotent: the inbox skips redeliveries and every change is an upsert to the event's state.
// Every change hints the housekeeping lists when the room has an unfinished task, since its priority changed with it.

/// <summary>A line's room before check-in, with the ETA. Lines already in house are not arrivals.</summary>
internal sealed class RoomAssignedConsumer(HousekeepingDbContext db, IRealtimeNotifier notifier) : IIntegrationEventHandler<RoomAssigned>
{
    public async Task HandleAsync(RoomAssigned integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var arrival = await db.Arrivals.SingleOrDefaultAsync(row => row.LineId == integrationEvent.LineId, cancellationToken);
        if (arrival is null)
        {
            arrival = ExpectedArrival.Create(context.TenantId, propertyId, integrationEvent.LineId);
            db.Arrivals.Add(arrival);
        }

        var room = new RoomId(integrationEvent.RoomId);
        arrival.Hold(room, integrationEvent.From, integrationEvent.To, integrationEvent.ExpectedArrivalTime);
        await db.SaveChangesAsync(cancellationToken);
        await TaskViews.HintArrivalChangedAsync(db, notifier, room, cancellationToken);
    }
}

/// <summary>Only the segment still recorded: a later <c>room-assigned</c> of the line may already have replaced it.</summary>
internal sealed class RoomUnassignedConsumer(HousekeepingDbContext db, IRealtimeNotifier notifier) : IIntegrationEventHandler<RoomUnassigned>
{
    public async Task HandleAsync(RoomUnassigned integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var room = new RoomId(integrationEvent.RoomId);
        if (await db.Arrivals
                .Where(row => row.LineId == integrationEvent.LineId && row.RoomId == room && row.From == integrationEvent.From)
                .ExecuteDeleteAsync(cancellationToken) > 0)
        {
            await TaskViews.HintArrivalChangedAsync(db, notifier, room, cancellationToken);
        }
    }
}

/// <summary>Checked in: the line is no longer an arrival — a tombstone, so a late <c>room-assigned</c> cannot revive it.</summary>
internal sealed class ArrivalCheckedInConsumer(HousekeepingDbContext db, IRealtimeNotifier notifier) : IIntegrationEventHandler<StayCheckedIn>
{
    public async Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var arrival = await db.Arrivals.SingleOrDefaultAsync(row => row.LineId == integrationEvent.ReservationLineId, cancellationToken);
        if (arrival is null)
        {
            arrival = ExpectedArrival.Create(context.TenantId, propertyId, integrationEvent.ReservationLineId);
            db.Arrivals.Add(arrival);
        }

        var room = new RoomId(integrationEvent.RoomId);
        arrival.MarkCheckedIn(room, integrationEvent.BusinessDate);
        await db.SaveChangesAsync(cancellationToken);
        await TaskViews.HintArrivalChangedAsync(db, notifier, room, cancellationToken);
    }
}
