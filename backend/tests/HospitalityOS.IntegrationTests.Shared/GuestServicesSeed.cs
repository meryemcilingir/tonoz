using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>GuestServices rows (raw SQL as <c>hos_app</c>), for tests needing another tenant's request (task 3.3).</summary>
public static class GuestServicesSeed
{
    /// <summary>An open front-office request of <paramref name="stayId"/> in <paramref name="roomId"/>, due in 30 minutes.</summary>
    public static async Task<Guid> SeedServiceRequestAsync(this PostgresFixture database, SeededHotel hotel, Guid roomId, Guid stayId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var requestId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO guestservices.service_requests (id, tenant_id, property_id, stay_id, room_id, reservation_id, reservation_line_ids, category,
                description, language, channel, status, department, routed_entity_id, priority, requested_for, target_minutes, level2_after_minutes,
                due_at, breached_at, escalation_level, reopen_count, created_by, created_at, clock_started_at, completed_at, cancelled_at)
            VALUES (@request, @tenant_id, @property_id, @stay, @room, NULL, '{}', 'Other', 'Seeded request of tenant B', 'en', 'GuestApp', 'Open',
                'FrontOffice', NULL, 'Normal', NULL, 30, 30, @now + interval '30 minutes', NULL, 0, 0, NULL, @now, @now, NULL, NULL);
            """,
            cancellationToken,
            ("request", requestId),
            ("room", roomId),
            ("stay", stayId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return requestId;
    }
}
