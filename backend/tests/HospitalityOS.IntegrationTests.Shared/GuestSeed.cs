using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>Guest rows (raw SQL as <c>hos_app</c>), for tests needing another tenant's guest (task 3.7).</summary>
public static class GuestSeed
{
    /// <summary>A guest profile with one food allergy and a marketing consent; returns (guest, preference).</summary>
    public static async Task<(Guid GuestId, Guid PreferenceId)> SeedGuestAsync(this PostgresFixture database, SeededHotel hotel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var guestId = Guid.CreateVersion7();
        var preferenceId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO guests.profiles (id, tenant_id, first_name, last_name, normalized_last_name, email, normalized_email, phone, language, vip_level,
                possible_duplicate_of, created_at, updated_at, erased_at)
            VALUES (@guest, @tenant_id, 'Seeded', 'Guest', 'GUEST', 'seeded.guest@example.test', 'SEEDED.GUEST@EXAMPLE.TEST', NULL, 'en', 0, NULL, now(), now(), NULL);
            INSERT INTO guests.preferences (id, tenant_id, guest_id, category, allergy_tag, department, value, source, recorded_by, recorded_at)
            VALUES (@preference, @tenant_id, @guest, 'Allergy', 'Food', NULL, 'Peanuts', 'Staff', NULL, now());
            INSERT INTO guests.consents (id, tenant_id, guest_id, type, granted, source, recorded_by, recorded_at)
            VALUES (gen_random_uuid(), @tenant_id, @guest, 'Marketing', true, 'Staff', NULL, now());
            """,
            cancellationToken,
            ("guest", guestId),
            ("preference", preferenceId),
            ("tenant_id", hotel.Tenant.TenantId.Value));
        await transaction.CommitAsync(cancellationToken);
        return (guestId, preferenceId);
    }
}
