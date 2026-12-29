using System.Data.Common;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Domain.Inventory;
using HospitalityOS.Modules.Reservations.Features.Common;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace HospitalityOS.Modules.Reservations.Features.Inventory;

/// <summary>What one sync of a property's inventory changed.</summary>
internal sealed record InventorySyncResult(bool Configured, int RowsCreated, int RowsRecounted, int RowsRemoved, int ConflictingRoomTypes)
{
    public static readonly InventorySyncResult NotConfigured = new(false, 0, 0, 0, 0);
}

/// <summary>
/// Keeps a property's room-type inventory in line with PropertySetup (task 1.3), set-based and idempotent:
/// <list type="number">
/// <item>creates the missing rows of <c>[today, today + 729]</c> for every room type, with the current active room count;</item>
/// <item>sets <c>physical_count</c> of every row from today on to the active room count where it differs;</item>
/// <item>removes future rows of deleted room types that hold nothing (no sold or blocked rooms);</item>
/// <item>reports dates where the recount broke R1 as <c>reservations.inventory-conflict-detected</c> — reality wins
/// (M1), nothing is reassigned or cancelled silently.</item>
/// </list>
/// Runs inside the caller's unit of work (consumer or command), as <c>hos_app</c> under RLS. "Today" is the business date
/// (<see cref="PropertyScope.TodayAsync"/>): a room added after midnight, before the night audit, is sold for last night too.
/// </summary>
internal sealed class InventorySync(ReservationsDbContext db, ITenantContext tenant, IPropertySetupApi setup, IIntegrationEventPublisher publisher, IClock clock)
{
    public async Task<InventorySyncResult> SyncAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        if (settings is null)
        {
            return InventorySyncResult.NotConfigured;
        }

        var tenantId = tenant.RequireTenantId().Value;
        var today = await PropertyScope.TodayAsync(db, propertyId, settings, clock, cancellationToken);
        var last = today.AddDays(RoomTypeInventory.HorizonDays - 1);
        var roomTypes = await setup.GetRoomTypesAsync(propertyId, cancellationToken);
        var ids = roomTypes.Select(type => type.Id.Value).ToArray();
        var counts = roomTypes.Select(type => type.ActiveRoomCount).ToArray();

        var created = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO reservations.room_type_inventory
                (tenant_id, room_type_id, date, property_id, physical_count, out_of_order, sold, blocked, overbooking_limit)
            SELECT {tenantId}, types.id, day::date, {propertyId.Value}, types.active_rooms, 0, 0, 0, 0
            FROM unnest({ids}::uuid[], {counts}::int[]) AS types(id, active_rooms),
                 generate_series({today}::date, {last}::date, interval '1 day') AS day
            ON CONFLICT (tenant_id, room_type_id, date) DO NOTHING
            """,
            cancellationToken);

        var recounted = await RecountAsync(tenantId, propertyId.Value, today, ids, counts, cancellationToken);

        var removed = await db.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM reservations.room_type_inventory
            WHERE tenant_id = {tenantId} AND property_id = {propertyId.Value} AND date >= {today}
              AND NOT (room_type_id = ANY({ids}::uuid[])) AND sold = 0 AND blocked = 0
            """,
            cancellationToken);

        var conflicts = recounted
            .Where(row => row.Conflict)
            .GroupBy(row => row.RoomTypeId)
            .ToList();
        foreach (var conflict in conflicts)
        {
            await publisher.PublishAsync(
                new InventoryConflictDetected(
                    conflict.Key,
                    [.. conflict.Select(row => row.Date).Order()],
                    InventoryConflictDetected.PhysicalCountReduced,
                    AffectedReservationIds: []),
                cancellationToken);
        }

        return new InventorySyncResult(true, created, recounted.Count, removed, conflicts.Count);
    }

    private async Task<List<(Guid RoomTypeId, DateOnly Date, bool Conflict)>> RecountAsync(
        Guid tenantId,
        Guid propertyId,
        DateOnly today,
        Guid[] ids,
        int[] counts,
        CancellationToken cancellationToken)
    {
        // UPDATE … RETURNING on the unit of work's connection and transaction (EF would wrap a composed query).
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("The inventory sync runs inside a unit of work.");
        await using var command = new NpgsqlCommand(
            """
            UPDATE reservations.room_type_inventory AS inventory
            SET physical_count = types.active_rooms
            FROM unnest(@ids::uuid[], @counts::int[]) AS types(id, active_rooms)
            WHERE inventory.tenant_id = @tenant AND inventory.property_id = @property AND inventory.date >= @today
              AND inventory.room_type_id = types.id AND inventory.physical_count <> types.active_rooms
            RETURNING inventory.room_type_id, inventory.date,
                      inventory.sold + inventory.blocked > inventory.physical_count - inventory.out_of_order + inventory.overbooking_limit
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("ids", ids);
        command.Parameters.AddWithValue("counts", counts);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("property", propertyId);
        command.Parameters.AddWithValue("today", today);

        var rows = new List<(Guid, DateOnly, bool)>();
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetGuid(0), reader.GetFieldValue<DateOnly>(1), reader.GetBoolean(2)));
        }

        return rows;
    }
}
