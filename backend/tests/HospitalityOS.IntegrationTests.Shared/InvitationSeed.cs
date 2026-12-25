using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>Invitation rows (raw SQL as <c>hos_app</c>), for tests needing another tenant's invitation (task 3.8).</summary>
public static class InvitationSeed
{
    /// <summary>A pending invitation of the hotel's property for a housekeeper, sent by <paramref name="invitedBy"/>.</summary>
    public static async Task<Guid> SeedInvitationAsync(this PostgresFixture database, SeededHotel hotel, Guid invitedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var invitationId = Guid.CreateVersion7();
        var email = $"seeded-{invitationId:N}@example.test";
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO identity.invitations (id, tenant_id, property_id, email, normalized_email, role_code, scope_type, scope_id, language,
                token_hash, invited_by, created_at, expires_at, status, closed_at, accepted_by, email_status, email_status_at)
            VALUES (@id, @tenant_id, @property_id, @email, upper(@email), 'HK', 'Property', @property_id, 'en',
                @hash, @invited_by, @now, @now + interval '7 days', 'Pending', NULL, NULL, 'Sent', @now);
            """,
            cancellationToken,
            ("id", invitationId),
            ("email", email),
            ("hash", System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            ("invited_by", invitedBy),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return invitationId;
    }
}
