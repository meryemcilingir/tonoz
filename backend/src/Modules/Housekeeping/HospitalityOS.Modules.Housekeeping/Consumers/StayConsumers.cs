using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Features.Common;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Consumers;

/// <summary>Keeps the local in-house copy (input of the stayover tasks and the VIP bonus).</summary>
internal sealed class StayCheckedInConsumer(HousekeepingDbContext db) : IIntegrationEventHandler<StayCheckedIn>
{
    public async Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId
            || await db.InHouseStays.AnyAsync(stay => stay.StayId == integrationEvent.StayId, cancellationToken))
        {
            return;
        }

        db.InHouseStays.Add(InHouseStay.Create(
            context.TenantId, propertyId, integrationEvent.StayId, new RoomId(integrationEvent.RoomId), integrationEvent.ExpectedDeparture, integrationEvent.Vip));
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// H1: check-out → the room is <c>Dirty</c> and gets one departure task for the stay (idempotent: the inbox skips a
/// redelivered event, and the unique departure index refuses a second task). Not-started stayovers of the stay are cancelled.
/// </summary>
internal sealed class StayCheckedOutConsumer(HousekeepingDbContext db, Cleaning cleaning) : IIntegrationEventHandler<StayCheckedOut>
{
    public async Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var roomId = new RoomId(integrationEvent.RoomId);
        var stay = await db.InHouseStays.SingleOrDefaultAsync(candidate => candidate.StayId == integrationEvent.StayId, cancellationToken);
        foreach (var stayover in await db.Tasks.Where(task => task.StayId == integrationEvent.StayId && task.Type == CleaningTaskType.Stayover).ToListAsync(cancellationToken))
        {
            stayover.CancelIfNotStarted();
        }

        await cleaning.SetAsync(propertyId, roomId, RoomCleanlinessState.Dirty, null, cancellationToken);
        if (!await db.Tasks.AnyAsync(task => task.Type == CleaningTaskType.Departure && task.StayId == integrationEvent.StayId && task.RoomId == roomId, cancellationToken))
        {
            await cleaning.CreateTaskAsync(propertyId, roomId, CleaningTaskType.Departure, stay?.Vip ?? false, integrationEvent.StayId, integrationEvent.BusinessDate, null, cancellationToken);
        }

        if (stay is not null)
        {
            db.InHouseStays.Remove(stay);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// F5/H2: the room the guest left is <c>Dirty</c> and gets a departure clean (unique per stay and room); the stay's
/// not-started stayover follows it to the new room.
/// </summary>
internal sealed class StayRoomMovedConsumer(HousekeepingDbContext db, Cleaning cleaning) : IIntegrationEventHandler<StayRoomMoved>
{
    public async Task HandleAsync(StayRoomMoved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var from = new RoomId(integrationEvent.FromRoomId);
        var to = new RoomId(integrationEvent.ToRoomId);
        var stay = await db.InHouseStays.SingleOrDefaultAsync(candidate => candidate.StayId == integrationEvent.StayId, cancellationToken);
        stay?.MoveTo(to);
        foreach (var stayover in await db.Tasks.Where(task => task.StayId == integrationEvent.StayId && task.Type == CleaningTaskType.Stayover && task.RoomId == from).ToListAsync(cancellationToken))
        {
            stayover.MoveTo(to);
        }

        await cleaning.SetAsync(propertyId, from, RoomCleanlinessState.Dirty, null, cancellationToken);
        if (!await db.Tasks.AnyAsync(task => task.Type == CleaningTaskType.Departure && task.StayId == integrationEvent.StayId && task.RoomId == from, cancellationToken))
        {
            await cleaning.CreateTaskAsync(propertyId, from, CleaningTaskType.Departure, stay?.Vip ?? false, integrationEvent.StayId, integrationEvent.BusinessDate, "Room move", cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>The stay now leaves later: its stayovers continue until the new departure.</summary>
internal sealed class StayExtendedConsumer(HousekeepingDbContext db) : IIntegrationEventHandler<StayExtended>
{
    public async Task HandleAsync(StayExtended integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var stay = await db.InHouseStays.SingleOrDefaultAsync(candidate => candidate.StayId == integrationEvent.StayId, cancellationToken);
        if (stay is not null)
        {
            stay.ExtendTo(integrationEvent.NewDeparture);
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>
/// Stayover tasks, generated daily when the business date advances (owner, 2026-12-13): one per in-house stay that does
/// not leave on the new date (unique per stay and date — a redelivery creates nothing). The occupied room becomes
/// <c>Dirty</c>. H6 (owner, 2026-12-15): stayovers of earlier dates that never started (<c>Open</c>/<c>Assigned</c>)
/// are closed as <c>Expired</c>; one already <c>InProgress</c> is kept, its room gets no new stayover and stays
/// <c>Cleaning</c>. Departure tasks are not touched.
/// </summary>
internal sealed class BusinessDateAdvancedConsumer(HousekeepingDbContext db, Cleaning cleaning, IIntegrationEventPublisher publisher) : IIntegrationEventHandler<BusinessDateAdvanced>
{
    public async Task HandleAsync(BusinessDateAdvanced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var date = integrationEvent.NewBusinessDate;
        var copy = await db.BusinessDates.SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken);
        if (copy is null)
        {
            db.BusinessDates.Add(HousekeepingBusinessDate.Create(context.TenantId, propertyId, date));
        }
        else
        {
            copy.MoveTo(date);
        }

        // Arrival segments (and check-in tombstones) that ended before the new date are history; a tombstone is kept for a
        // day at least, long enough for any late room event of its line.
        await db.Arrivals.Where(arrival => arrival.PropertyId == propertyId && arrival.To < date).ExecuteDeleteAsync(cancellationToken);
        var earlier = await db.Tasks
            .Where(task => task.PropertyId == propertyId && task.Type == CleaningTaskType.Stayover && task.BusinessDate < date
                && (task.Status == CleaningTaskStatus.Open || task.Status == CleaningTaskStatus.Assigned || task.Status == CleaningTaskStatus.InProgress
                    || task.Status == CleaningTaskStatus.Deferred))
            .ToListAsync(cancellationToken);
        foreach (var old in earlier)
        {
            old.ExpireIfNotStarted();
        }

        var beingCleaned = earlier.Where(task => task.Status == CleaningTaskStatus.InProgress).Select(task => task.RoomId).ToHashSet();

        var stays = await db.InHouseStays.Where(stay => stay.PropertyId == propertyId && stay.ExpectedDeparture > date).OrderBy(stay => stay.StayId).ToListAsync(cancellationToken);
        var existing = (await db.Tasks
                .Where(task => task.PropertyId == propertyId && task.Type == CleaningTaskType.Stayover && task.BusinessDate == date)
                .Select(task => task.StayId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        // H4: a room still on Do Not Disturb gets its new stayover deferred from the start (owner, 2026-12-25).
        var doNotDisturb = (await db.Privacy.Where(row => row.PropertyId == propertyId && row.State == RoomPrivacyState.DoNotDisturb).Select(row => row.RoomId).ToListAsync(cancellationToken)).ToHashSet();
        var deferred = new List<CleaningTask>();
        foreach (var stay in stays.Where(stay => !existing.Contains(stay.StayId) && !beingCleaned.Contains(stay.RoomId)))
        {
            await cleaning.SetAsync(propertyId, stay.RoomId, RoomCleanlinessState.Dirty, null, cancellationToken);
            var task = await cleaning.CreateTaskAsync(propertyId, stay.RoomId, CleaningTaskType.Stayover, stay.Vip, stay.StayId, date, null, cancellationToken);
            if (doNotDisturb.Contains(stay.RoomId) && task.DeferForDoNotDisturb())
            {
                deferred.Add(task);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var task in deferred)
        {
            await publisher.PublishAsync(new CleaningTaskDeferred(task.Id, task.RoomId.Value, CleaningTaskDeferred.DoNotDisturb), cancellationToken);
        }
    }
}
