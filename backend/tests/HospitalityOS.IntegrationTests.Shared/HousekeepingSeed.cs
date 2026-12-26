using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>Housekeeping rows (raw SQL as <c>hos_app</c>), for tests needing another tenant's tasks.</summary>
public static class HousekeepingSeed
{
    /// <summary>The room's cleanliness (Dirty) and an open departure task for <paramref name="stayId"/>; returns the task id.</summary>
    public static async Task<Guid> SeedCleaningTaskAsync(this PostgresFixture database, SeededHotel hotel, Guid roomId, Guid stayId, DateOnly businessDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var taskId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO housekeeping.room_cleanliness (tenant_id, room_id, property_id, state, updated_at, updated_by)
            VALUES (@tenant_id, @room, @property_id, 'Dirty', @now, NULL)
            ON CONFLICT DO NOTHING;
            INSERT INTO housekeeping.cleaning_tasks (id, tenant_id, property_id, room_id, type, status, assignee_id, priority_score, due_by,
                source_request_id, notes, stay_id, business_date, created_at, started_at, completed_at)
            VALUES (@task, @tenant_id, @property_id, @room, 'Departure', 'Open', NULL, 50, NULL, NULL, NULL, @stay, @date, @now, NULL, NULL);
            """,
            cancellationToken,
            ("task", taskId),
            ("room", roomId),
            ("stay", stayId),
            ("date", businessDate),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return taskId;
    }
}

/// <summary>Maintenance rows (raw SQL as <c>hos_app</c>), for tests needing another tenant's work orders and periods.</summary>
public static class MaintenanceSeed
{
    /// <summary>An open work order and an out-of-service period (from <paramref name="from"/>, open-ended) for the room.</summary>
    public static async Task<(Guid WorkOrderId, Guid PeriodId)> SeedMaintenanceAsync(this PostgresFixture database, SeededHotel hotel, Guid roomId, DateOnly from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var workOrderId = Guid.CreateVersion7();
        var periodId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO maintenance.work_orders (id, tenant_id, property_id, room_id, location, category, priority, status, description, created_at)
            VALUES (@order, @tenant_id, @property_id, @room, NULL, 'Hvac', 'High', 'Open', 'Seeded', @now);
            INSERT INTO maintenance.operational_periods (id, tenant_id, property_id, room_id, state, from_date, to_date, reason, work_order_id, created_at)
            VALUES (@period, @tenant_id, @property_id, @room, 'OutOfService', @from, NULL, 'Seeded', @order, @now);
            """,
            cancellationToken,
            ("order", workOrderId),
            ("period", periodId),
            ("room", roomId),
            ("from", from),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return (workOrderId, periodId);
    }

    /// <summary>A photo row of a work order (no file behind it): for routes that take a photo id (owner, 2026-12-26).</summary>
    public static async Task<Guid> SeedWorkOrderPhotoAsync(this PostgresFixture database, SeededHotel hotel, Guid workOrderId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var photoId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO maintenance.work_order_photos (id, tenant_id, property_id, work_order_id, storage_key, width, height, size_bytes, uploaded_by, uploaded_at)
            VALUES (@photo, @tenant_id, @property_id, @order,
                    'tenants/' || @tenant_id::text || '/properties/' || @property_id::text || '/maintenance/work-orders/' || @order::text || '/' || @photo::text || '.jpg',
                    10, 10, 100, NULL, @now);
            """,
            cancellationToken,
            ("photo", photoId),
            ("order", workOrderId),
            ("now", TestClock.Now),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return photoId;
    }
}
