using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>Notification rows (raw SQL as <c>hos_app</c>), for tests needing another tenant's notifications.</summary>
public static class NotificationsSeed
{
    /// <summary>An unread "task assigned" notification for <paramref name="recipientId"/> in the hotel's property.</summary>
    public static async Task<Guid> SeedNotificationAsync(this PostgresFixture database, SeededHotel hotel, Guid recipientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var notificationId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO notifications.notifications (id, tenant_id, property_id, recipient_id, kind, severity, parameters, link, source_event_id, created_at, read_at)
            VALUES (@id, @tenant_id, @property_id, @recipient, 'task-assigned', 'info', '{"room":"101"}'::jsonb, '/housekeeping/my-tasks', @id, @now, NULL);
            """,
            cancellationToken,
            ("id", notificationId),
            ("recipient", recipientId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return notificationId;
    }
}
