using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Insights.Contracts;
using HospitalityOS.Modules.Insights.Domain;
using HospitalityOS.Modules.Insights.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Insights.Features.RoomBoard;

/// <summary>
/// One room of the Live Room Board: the four dimensions (ADR-0005) and the flags derived for the business date.
/// <c>Operational</c>: the Maintenance period covering the date, else <c>InService</c>. <c>Privacy</c>: GuestServices' DND/MUR (task 3.3). <c>Cleanliness</c> null = Housekeeping has not reported the room. No guest names (events carry none).
/// <c>ExpectedArrivalTime</c> (additive): the ETA of today's arrival in the property's local time, null without one.
/// </summary>
internal sealed record RoomBoardEntry(
    Guid RoomId,
    string? Number,
    int? Floor,
    Guid? RoomTypeId,
    string? RoomTypeCode,
    string Occupancy,
    string? Cleanliness,
    string Operational,
    string Privacy,
    Guid? StayId,
    bool ArrivalToday,
    bool DepartureToday,
    IReadOnlyList<string> Flags,
    long Sequence,
    TimeOnly? ExpectedArrivalTime = null);

internal sealed record RoomBoardResponse(DateOnly BusinessDate, long Sequence, IReadOnlyList<RoomBoardEntry> Rooms);

/// <summary>The board read model: rows of the event consumers, entries for the API and the realtime hints.</summary>
internal sealed class Board(InsightsDbContext db, ITenantContext tenant, IRealtimeNotifier notifier, IClock clock)
{
    public const string Vip = "Vip";

    /// <summary>An arrival segment of the room overlaps one of its out-of-order/out-of-service periods (M2).</summary>
    public const string Conflict = "Conflict";

    /// <summary>Properties whose sequence row this unit of work has locked (<see cref="LockAsync"/>).</summary>
    private readonly HashSet<PropertyId> _locked = [];

    /// <summary>The room's row, created (partial) when the event arrives before <c>property.room-changed</c>.</summary>
    public async Task<BoardRoom> RoomAsync(PropertyId propertyId, Guid roomId, CancellationToken cancellationToken)
    {
        // Read-then-insert: under the property's board lock, so two consumers never both create the row.
        await LockAsync(propertyId, cancellationToken);
        var room = db.Rooms.Local.FirstOrDefault(candidate => candidate.RoomId == roomId)
            ?? await db.Rooms.SingleOrDefaultAsync(candidate => candidate.RoomId == roomId, cancellationToken);
        if (room is null)
        {
            room = new BoardRoom { TenantId = tenant.RequireTenantId(), PropertyId = propertyId, RoomId = roomId, UpdatedAt = clock.UtcNow };
            db.Rooms.Add(room);
        }

        return room;
    }

    /// <summary>
    /// The property's business date: Insights' copy of FrontDesk's; before FrontDesk reported one, the property's local
    /// date (FrontDesk starts its business date there too); without a known time zone the UTC date.
    /// </summary>
    public async Task<DateOnly> BusinessDateAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var copy = await db.BusinessDates.AsNoTracking().Where(row => row.PropertyId == propertyId).Select(row => (DateOnly?)row.Date).SingleOrDefaultAsync(cancellationToken);
        if (copy is { } date)
        {
            return date;
        }

        var zone = await db.Properties.AsNoTracking().Where(row => row.PropertyId == propertyId).Select(row => row.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        return zone is null
            ? DateOnly.FromDateTime(clock.UtcNow.UtcDateTime)
            : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
    }

    /// <summary>Moves Insights' business date forward (F8) or sets it the first time.</summary>
    public async Task SetBusinessDateAsync(PropertyId propertyId, DateOnly date, bool onlyIfMissing, CancellationToken cancellationToken)
    {
        // Read-then-insert: under the property's board lock (two first check-outs of a day both inserted the row).
        await LockAsync(propertyId, cancellationToken);
        var copy = db.BusinessDates.Local.FirstOrDefault(row => row.PropertyId == propertyId)
            ?? await db.BusinessDates.SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken);
        if (copy is null)
        {
            db.BusinessDates.Add(new InsightsBusinessDate { TenantId = tenant.RequireTenantId(), PropertyId = propertyId, Date = date });
        }
        else if (!onlyIfMissing && date > copy.Date)
        {
            copy.Date = date;
        }
    }

    /// <summary>
    /// Saves the consumer's changes, gives every changed room the next board sequence and tells the board group (after
    /// the commit, realtime.md §6) with the rooms' new entries. <paramref name="roomIds"/> null = every room of the property.
    /// </summary>
    public async Task PublishAsync(PropertyId propertyId, IReadOnlyCollection<Guid>? roomIds, CancellationToken cancellationToken)
    {
        await LockAsync(propertyId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var rooms = await db.Rooms
            .Where(room => room.PropertyId == propertyId && (roomIds == null || roomIds.Contains(room.RoomId)))
            .ToListAsync(cancellationToken);
        if (rooms.Count == 0)
        {
            return;
        }

        var sequence = await NextSequenceAsync(propertyId, rooms.Count, cancellationToken);
        var next = sequence - rooms.Count;
        foreach (var room in rooms.OrderBy(room => room.RoomId))
        {
            room.Sequence = ++next;
            room.UpdatedAt = clock.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
        var entries = await EntriesAsync(propertyId, rooms, cancellationToken);
        await notifier.NotifyBoardAsync(new RealtimeMessage(InsightsMessageTypes.RoomBoardChanged, new { rooms = entries }, sequence), cancellationToken);
    }

    /// <summary>The whole board of the property, ordered by floor and number.</summary>
    public async Task<RoomBoardResponse> ReadAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var rooms = await db.Rooms.AsNoTracking().Where(room => room.PropertyId == propertyId && room.IsActive).ToListAsync(cancellationToken);
        var sequence = await db.BoardSequences.AsNoTracking().Where(row => row.PropertyId == propertyId).Select(row => row.Value).SingleOrDefaultAsync(cancellationToken);
        return new RoomBoardResponse(await BusinessDateAsync(propertyId, cancellationToken), sequence, await EntriesAsync(propertyId, rooms, cancellationToken));
    }

    private async Task<IReadOnlyList<RoomBoardEntry>> EntriesAsync(PropertyId propertyId, IReadOnlyList<BoardRoom> rooms, CancellationToken cancellationToken)
    {
        var date = await BusinessDateAsync(propertyId, cancellationToken);
        var roomIds = rooms.Select(room => room.RoomId).ToList();
        var types = await db.RoomTypes.AsNoTracking().Where(type => type.PropertyId == propertyId).ToDictionaryAsync(type => type.RoomTypeId, type => type.Code, cancellationToken);
        var stays = await db.Stays.AsNoTracking().Where(stay => roomIds.Contains(stay.RoomId)).ToListAsync(cancellationToken);
        var arrivals = await db.Arrivals.AsNoTracking().Where(arrival => roomIds.Contains(arrival.RoomId) && arrival.To > date).ToListAsync(cancellationToken);
        var periods = await db.Periods.AsNoTracking().Where(period => roomIds.Contains(period.RoomId) && (period.To == null || period.To > date)).ToListAsync(cancellationToken);

        return
        [
            .. rooms
                .OrderBy(room => room.Floor ?? int.MaxValue)
                .ThenBy(room => room.Number, StringComparer.Ordinal)
                .Select(room =>
                {
                    var stay = room.StayId is { } stayId ? stays.FirstOrDefault(candidate => candidate.StayId == stayId) : null;
                    var roomArrivals = arrivals.Where(arrival => arrival.RoomId == room.RoomId).ToList();
                    var roomPeriods = periods.Where(period => period.RoomId == room.RoomId).ToList();
                    var flags = new List<string>();
                    if (stay?.Vip == true)
                    {
                        flags.Add(Vip);
                    }

                    if (roomArrivals.Any(arrival => roomPeriods.Any(period => period.Overlaps(arrival.From, arrival.To))))
                    {
                        flags.Add(Conflict);
                    }

                    var arrivalToday = roomArrivals.Where(arrival => arrival.From == date).ToList();
                    return new RoomBoardEntry(
                        room.RoomId,
                        room.Number,
                        room.Floor,
                        room.RoomTypeId,
                        room.RoomTypeId is { } typeId ? types.GetValueOrDefault(typeId) : null,
                        room.Occupancy,
                        room.Cleanliness,
                        roomPeriods.FirstOrDefault(period => period.Covers(date))?.State ?? "InService",
                        room.Privacy,
                        room.StayId,
                        arrivalToday.Count > 0,
                        room.Occupancy == "Occupied" && stay?.ExpectedDeparture == date,
                        flags,
                        room.Sequence,
                        arrivalToday.Select(arrival => arrival.ExpectedArrivalTime).Where(time => time is not null).Min());
                }),
        ];
    }

    /// <summary>
    /// Lock ordering (messaging-and-consistency.md, "Lock ordering"): the row lock of the property's board sequence
    /// (created if missing, value unchanged) is the first lock every board writer takes in its transaction — before any
    /// write to the board's tables, an <c>ExecuteDelete</c> included. Board writers of one property are thereby
    /// serialised and take every further row lock in the same order. Without it a consumer that had already written
    /// room X waited for the sequence row while another one held that row and wanted room X (40P01 in the seed).
    /// Taken once per transaction (the board is scoped to the consumer's unit of work).
    /// </summary>
    public async Task LockAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        if (_locked.Contains(propertyId))
        {
            return;
        }

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO insights.board_sequences (tenant_id, property_id, value) VALUES ({tenant.RequireTenantId().Value}, {propertyId.Value}, 0)
            ON CONFLICT (tenant_id, property_id) DO UPDATE SET value = insights.board_sequences.value
            """,
            cancellationToken);
        _locked.Add(propertyId);
    }

    private async Task<long> NextSequenceAsync(PropertyId propertyId, int count, CancellationToken cancellationToken)
    {
        // One row per property; the row lock serialises concurrent consumers of the property, so numbers never repeat.
        var values = await db.Database.SqlQuery<long>(
                $"""
                INSERT INTO insights.board_sequences (tenant_id, property_id, value) VALUES ({tenant.RequireTenantId().Value}, {propertyId.Value}, {count})
                ON CONFLICT (tenant_id, property_id) DO UPDATE SET value = insights.board_sequences.value + {count}
                RETURNING value AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return values[0];
    }
}
