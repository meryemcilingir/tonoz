using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Insights.Domain;
using HospitalityOS.Modules.Insights.Infrastructure;
using HospitalityOS.Modules.Maintenance.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Insights.Features.RoomBoard;

/// <summary>
/// The Insights rebuild (owner, 2026-12-14; modules.md §2): a maintenance job an administrator starts by hand (process
/// mode <c>rebuild-insights</c>), the only Insights code that calls the source modules' query contracts — at run time the
/// board stays event-fed. Per property it rebuilds the Live Room Board from the owners' state: rooms and room types
/// (PropertySetup), in-house stays (FrontDesk), cleanliness (Housekeeping), out-of-order/out-of-service periods
/// (Maintenance), arrivals before check-in (Reservations), the business date and the time zone. Privacy (DND/MUR) is
/// kept from the board (GuestServices offers no list). Every room gets a new board sequence and the board group a
/// full update. The timeline is not rebuilt: its events are gone from the sources. Running it again changes nothing.
/// </summary>
internal sealed record RebuildBoard : ICommand<Result>
{
    public const string JobName = "insights.rebuild-board";
}

internal sealed class RebuildBoardHandler(
    InsightsDbContext db,
    ITenantContext tenant,
    Board board,
    IPropertySetupApi setup,
    IFrontDeskApi frontDesk,
    IHousekeepingApi housekeeping,
    IMaintenanceApi maintenance,
    IReservationsApi reservations,
    IClock clock) : ICommandHandler<RebuildBoard, Result>
{
    public async Task<Result> HandleAsync(RebuildBoard request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var tenantId = tenant.RequireTenantId();
        await board.LockAsync(propertyId, cancellationToken);

        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        if (settings is not null && await db.Properties.SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken) is { } known)
        {
            known.TimeZoneId = settings.TimeZoneId;
        }
        else if (settings is not null)
        {
            db.Properties.Add(new InsightsProperty { TenantId = tenantId, PropertyId = propertyId, TimeZoneId = settings.TimeZoneId });
        }

        if (await frontDesk.GetBusinessDateAsync(cancellationToken) is { } businessDate)
        {
            await board.SetBusinessDateAsync(propertyId, businessDate, onlyIfMissing: false, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        var today = await board.BusinessDateAsync(propertyId, cancellationToken);

        var types = await setup.GetRoomTypesAsync(propertyId, cancellationToken);
        await db.RoomTypes.Where(row => row.PropertyId == propertyId).ExecuteDeleteAsync(cancellationToken);
        db.RoomTypes.AddRange(types.Select(type => new BoardRoomType { TenantId = tenantId, PropertyId = propertyId, RoomTypeId = type.Id.Value, Code = type.Code }));

        var stays = await frontDesk.ListInHouseStaysAsync(cancellationToken);
        await db.Stays.Where(row => row.PropertyId == propertyId).ExecuteDeleteAsync(cancellationToken);
        db.Stays.AddRange(stays.Select(stay => new BoardStay
        {
            TenantId = tenantId,
            PropertyId = propertyId,
            StayId = stay.StayId,
            LineId = stay.LineId,
            RoomId = stay.RoomId,
            Vip = stay.Vip,
            ExpectedDeparture = stay.ExpectedDeparture,
        }));

        var periods = await maintenance.ListPeriodsAsync(propertyId, today, cancellationToken);
        await db.Periods.Where(row => row.PropertyId == propertyId).ExecuteDeleteAsync(cancellationToken);
        db.Periods.AddRange(periods.Select(period => new BoardPeriod
        {
            TenantId = tenantId,
            PropertyId = propertyId,
            PeriodId = period.PeriodId,
            RoomId = period.RoomId,
            State = period.State,
            From = period.From,
            To = period.To,
        }));

        var arrivals = await reservations.ListArrivalSegmentsAsync(today, cancellationToken);
        await db.Arrivals.Where(row => row.PropertyId == propertyId).ExecuteDeleteAsync(cancellationToken);
        db.Arrivals.AddRange(arrivals.Select(arrival => new BoardArrival
        {
            TenantId = tenantId,
            PropertyId = propertyId,
            LineId = arrival.LineId,
            ReservationId = arrival.ReservationId,
            RoomId = arrival.RoomId,
            From = arrival.From,
            To = arrival.To,
            ExpectedArrivalTime = arrival.ExpectedArrivalTime,
        }));

        var rooms = await setup.GetRoomsAsync(propertyId, cancellationToken);
        var ids = rooms.Select(room => room.Id.Value).ToList();
        await db.Rooms.Where(row => row.PropertyId == propertyId && !ids.Contains(row.RoomId)).ExecuteDeleteAsync(cancellationToken);
        var existing = await db.Rooms.Where(row => row.PropertyId == propertyId).ToDictionaryAsync(row => row.RoomId, cancellationToken);
        var stayInRoom = stays.ToDictionary(stay => stay.RoomId);
        foreach (var room in rooms)
        {
            if (!existing.TryGetValue(room.Id.Value, out var row))
            {
                row = new BoardRoom { TenantId = tenantId, PropertyId = propertyId, RoomId = room.Id.Value, UpdatedAt = clock.UtcNow };
                db.Rooms.Add(row);
            }

            row.Number = room.Number;
            row.Floor = room.Floor;
            row.RoomTypeId = room.RoomTypeId.Value;
            row.IsActive = room.IsActive;
            var stay = stayInRoom.GetValueOrDefault(room.Id.Value);
            row.Occupancy = stay is null ? "Vacant" : "Occupied";
            row.StayId = stay?.StayId;
            row.Cleanliness = (await housekeeping.GetCleanlinessAsync(propertyId, room.Id, cancellationToken))?.ToString();
        }

        await board.PublishAsync(propertyId, null, cancellationToken);
        return Result.Success();
    }
}
