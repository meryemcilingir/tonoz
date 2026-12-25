using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Insights.Domain;
using HospitalityOS.Modules.Insights.Features.RoomBoard;
using HospitalityOS.Modules.Insights.Infrastructure;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.PropertySetup.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Insights.Consumers;

// Live Room Board projection (task 2.5). Each consumer updates its part of the read model, then Board.PublishAsync saves,
// numbers the changed rooms and pushes their entries to the board group after the commit. Idempotent: the inbox skips a
// redelivered event, and every change is an upsert to the event's state.

/// <summary>Structure: number, floor, type, active (PropertySetup).</summary>
internal sealed class BoardRoomChangedConsumer(Board board) : IIntegrationEventHandler<RoomChanged>
{
    public async Task HandleAsync(RoomChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var room = await board.RoomAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        room.Number = integrationEvent.Number;
        room.Floor = integrationEvent.Floor;
        room.RoomTypeId = integrationEvent.RoomTypeId;
        room.IsActive = integrationEvent.IsActive;
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

/// <summary>Room type codes for the board.</summary>
internal sealed class BoardRoomTypeChangedConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<RoomTypeChanged>
{
    public async Task HandleAsync(RoomTypeChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var type = await db.RoomTypes.SingleOrDefaultAsync(row => row.RoomTypeId == integrationEvent.RoomTypeId, cancellationToken);
        if (type is null)
        {
            db.RoomTypes.Add(new BoardRoomType { TenantId = context.TenantId, PropertyId = propertyId, RoomTypeId = integrationEvent.RoomTypeId, Code = integrationEvent.Code });
        }
        else
        {
            type.Code = integrationEvent.Code;
        }

        var rooms = await db.Rooms.Where(room => room.RoomTypeId == integrationEvent.RoomTypeId).Select(room => room.RoomId).ToListAsync(cancellationToken);
        await board.PublishAsync(propertyId, rooms, cancellationToken);
    }
}

/// <summary>Dimension 1, occupancy (FrontDesk).</summary>
internal sealed class BoardOccupancyConsumer(Board board) : IIntegrationEventHandler<RoomOccupancyChanged>
{
    public async Task HandleAsync(RoomOccupancyChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var room = await board.RoomAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        room.Occupancy = integrationEvent.State;
        room.StayId = integrationEvent.State == "Occupied" ? integrationEvent.StayId : null;
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

/// <summary>The in-house stay (VIP, departure) replaces the line's arrival.</summary>
internal sealed class BoardStayCheckedInConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<StayCheckedIn>
{
    public async Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        if (!await db.Stays.AnyAsync(stay => stay.StayId == integrationEvent.StayId, cancellationToken))
        {
            db.Stays.Add(new BoardStay
            {
                TenantId = context.TenantId,
                PropertyId = propertyId,
                StayId = integrationEvent.StayId,
                LineId = integrationEvent.ReservationLineId,
                RoomId = integrationEvent.RoomId,
                Vip = integrationEvent.Vip,
                ExpectedDeparture = integrationEvent.ExpectedDeparture,
            });
        }

        await db.Arrivals.Where(arrival => arrival.LineId == integrationEvent.ReservationLineId).ExecuteDeleteAsync(cancellationToken);
        await board.SetBusinessDateAsync(propertyId, integrationEvent.BusinessDate, onlyIfMissing: true, cancellationToken);
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

internal sealed class BoardStayExtendedConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<StayExtended>
{
    public async Task HandleAsync(StayExtended integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var stay = await db.Stays.SingleOrDefaultAsync(candidate => candidate.StayId == integrationEvent.StayId, cancellationToken);
        if (stay is null)
        {
            return;
        }

        stay.ExpectedDeparture = integrationEvent.NewDeparture;
        await board.PublishAsync(propertyId, [stay.RoomId], cancellationToken);
    }
}

internal sealed class BoardStayRoomMovedConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<StayRoomMoved>
{
    public async Task HandleAsync(StayRoomMoved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var stay = await db.Stays.SingleOrDefaultAsync(candidate => candidate.StayId == integrationEvent.StayId, cancellationToken);
        if (stay is not null)
        {
            stay.RoomId = integrationEvent.ToRoomId;
        }

        await board.PublishAsync(propertyId, [integrationEvent.FromRoomId, integrationEvent.ToRoomId], cancellationToken);
    }
}

internal sealed class BoardStayCheckedOutConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<StayCheckedOut>
{
    public async Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        await db.Stays.Where(stay => stay.StayId == integrationEvent.StayId).ExecuteDeleteAsync(cancellationToken);
        await board.SetBusinessDateAsync(propertyId, integrationEvent.BusinessDate, onlyIfMissing: true, cancellationToken);
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

/// <summary>A new business date changes arrivals, departures and the operational state of every room.</summary>
internal sealed class BoardBusinessDateAdvancedConsumer(Board board) : IIntegrationEventHandler<BusinessDateAdvanced>
{
    public async Task HandleAsync(BusinessDateAdvanced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        await board.SetBusinessDateAsync(propertyId, integrationEvent.NewBusinessDate, onlyIfMissing: false, cancellationToken);
        await board.PublishAsync(propertyId, null, cancellationToken);
    }
}

/// <summary>Dimension 2, cleanliness (Housekeeping).</summary>
internal sealed class BoardCleanlinessConsumer(Board board) : IIntegrationEventHandler<RoomCleanlinessChanged>
{
    public async Task HandleAsync(RoomCleanlinessChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var room = await board.RoomAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        room.Cleanliness = integrationEvent.State;
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

/// <summary>Dimension 4, privacy (GuestServices, task 3.3): Do Not Disturb / Make Up Room.</summary>
internal sealed class BoardPrivacyConsumer(Board board) : IIntegrationEventHandler<RoomPrivacyChanged>
{
    public async Task HandleAsync(RoomPrivacyChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var room = await board.RoomAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        room.Privacy = integrationEvent.State;
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

/// <summary>Dimension 3, operational (Maintenance): periods; the state shown is the one covering the business date.</summary>
internal sealed class BoardOperationalConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<RoomOperationalStatusChanged>
{
    public async Task HandleAsync(RoomOperationalStatusChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var period = await db.Periods.SingleOrDefaultAsync(row => row.PeriodId == integrationEvent.PeriodId, cancellationToken);
        if (integrationEvent.State == "InService")
        {
            if (period is not null)
            {
                period.To = integrationEvent.From < period.From ? period.From : integrationEvent.From;
            }
        }
        else if (period is null)
        {
            db.Periods.Add(new BoardPeriod
            {
                TenantId = context.TenantId,
                PropertyId = propertyId,
                PeriodId = integrationEvent.PeriodId,
                RoomId = integrationEvent.RoomId,
                State = integrationEvent.State,
                From = integrationEvent.From,
                To = integrationEvent.To,
            });
        }

        await board.RoomAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
    }
}

/// <summary>A line's room before check-in (ArrivalToday, conflicts). Lines already in house are not arrivals.</summary>
internal sealed class BoardRoomAssignedConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<RoomAssigned>
{
    public async Task HandleAsync(RoomAssigned integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        if (await db.Stays.AnyAsync(stay => stay.LineId == integrationEvent.LineId, cancellationToken))
        {
            return;
        }

        var arrival = await db.Arrivals.SingleOrDefaultAsync(row => row.LineId == integrationEvent.LineId, cancellationToken);
        var touched = new List<Guid> { integrationEvent.RoomId };
        if (arrival is null)
        {
            arrival = new BoardArrival { TenantId = context.TenantId, PropertyId = propertyId, LineId = integrationEvent.LineId };
            db.Arrivals.Add(arrival);
        }
        else
        {
            touched.Add(arrival.RoomId);
        }

        arrival.ReservationId = integrationEvent.ReservationId;
        arrival.RoomId = integrationEvent.RoomId;
        arrival.From = integrationEvent.From;
        arrival.To = integrationEvent.To;
        arrival.ExpectedArrivalTime = integrationEvent.ExpectedArrivalTime;
        await board.RoomAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        await board.PublishAsync(propertyId, [.. touched.Distinct()], cancellationToken);
    }
}

internal sealed class BoardRoomUnassignedConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<RoomUnassigned>
{
    public async Task HandleAsync(RoomUnassigned integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        // Only the segment that is still recorded: a later room-assigned of the line may already have replaced it.
        var removed = await db.Arrivals
            .Where(row => row.LineId == integrationEvent.LineId && row.RoomId == integrationEvent.RoomId && row.From == integrationEvent.From)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed > 0)
        {
            await board.PublishAsync(propertyId, [integrationEvent.RoomId], cancellationToken);
        }
    }
}

/// <summary>The property's time zone: its local date is "today" until FrontDesk reports a business date.</summary>
internal sealed class BoardPropertySettingsConsumer(InsightsDbContext db, Board board) : IIntegrationEventHandler<PropertySettingsChanged>
{
    public async Task HandleAsync(PropertySettingsChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || integrationEvent.TimeZoneId is not { } zone)
        {
            return;
        }

        // Lock ordering: the property board lock is the first database operation of every board consumer.
        await board.LockAsync(propertyId, cancellationToken);

        var property = await db.Properties.SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken);
        if (property is null)
        {
            db.Properties.Add(new InsightsProperty { TenantId = context.TenantId, PropertyId = propertyId, TimeZoneId = zone });
        }
        else
        {
            property.TimeZoneId = zone;
        }

        await board.PublishAsync(propertyId, null, cancellationToken);
    }
}
