using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

public static class NotificationSeed
{
    /// <summary>A shift handover of the hotel (task 3.9), not approved: for routes that take a handover id.</summary>
    public static async Task<Guid> SeedHandoverAsync(this PostgresFixture database, SeededHotel hotel, Guid preparedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var handoverId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO notifications.handovers (id, tenant_id, property_id, shift, note, prepared_by, prepared_at, approved_by, approved_at)
            VALUES (@id, @tenant_id, @property_id, 'Night', 'Seeded handover of tenant B', @by, @now, NULL, NULL);
            """,
            cancellationToken,
            ("id", handoverId),
            ("by", preparedBy),
            ("now", TestClock.Now),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return handoverId;
    }
}
