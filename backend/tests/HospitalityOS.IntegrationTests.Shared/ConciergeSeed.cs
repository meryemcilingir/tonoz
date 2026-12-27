using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>The concierge resources of a hotel (tasks 4.1–4.3): a knowledge entry and a pending proposal of a stay.</summary>
public sealed record SeededConcierge(Guid KnowledgeEntryId, Guid ConversationId, Guid InvocationId);

public static class ConciergeSeed
{
    /// <summary>A knowledge entry and a stay's conversation with a pending handover proposal: for routes that take their ids.</summary>
    public static async Task<SeededConcierge> SeedConciergeAsync(this PostgresFixture database, SeededHotel hotel, Guid stayId, Guid reservationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var seeded = new SeededConcierge(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO concierge.knowledge_entries (id, tenant_id, property_id, language, title, body, is_active, created_at, updated_at)
            VALUES (@knowledge, @tenant_id, @property_id, 'en', 'Seeded knowledge of tenant B', 'Seeded answer of tenant B', true, @now, @now);
            INSERT INTO concierge.conversations (id, tenant_id, property_id, stay_id, reservation_id, language, created_at, last_message_at)
            VALUES (@conversation, @tenant_id, @property_id, @stay, @reservation, 'en', @now, @now);
            INSERT INTO concierge.tool_invocations (id, tenant_id, property_id, conversation_id, stay_id, message_id, tool, status, arguments, details, created_at, expires_at)
            VALUES (@invocation, @tenant_id, @property_id, @conversation, @stay, NULL, 'handover_to_reception', 'Proposed',
                    '{"summary":"Seeded summary of tenant B"}'::jsonb, '{"kind":"handover","summary":"Seeded summary of tenant B"}'::jsonb, @now, @expires);
            """,
            cancellationToken,
            ("knowledge", seeded.KnowledgeEntryId),
            ("conversation", seeded.ConversationId),
            ("invocation", seeded.InvocationId),
            ("stay", stayId),
            ("reservation", reservationId),
            ("now", TestClock.Now),
            ("expires", TestClock.Now.AddYears(10)),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return seeded;
    }
}

/// <summary>A recovery case of a stay with a credit waiting for approval (task 4.7): for routes that take their ids.</summary>
public sealed record SeededRecovery(Guid CaseId, Guid ActionId);

public static class RecoverySeed
{
    public static async Task<SeededRecovery> SeedRecoveryAsync(this PostgresFixture database, SeededHotel hotel, Guid stayId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var seeded = new SeededRecovery(Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO guestservices.recovery_cases (id, tenant_id, property_id, stay_id, room_id, status, score, opened_at, last_signal_at)
            VALUES (@case, @tenant_id, @property_id, @stay, NULL, 'Open', 90, @now, @now);
            INSERT INTO guestservices.recovery_actions (id, tenant_id, property_id, case_id, kind, text, amount, currency, status, created_by, created_at)
            VALUES (@action, @tenant_id, @property_id, @case, 'Credit', 'Seeded credit of tenant B', 500, @currency, 'PendingApproval', @tenant_id, @now);
            """,
            cancellationToken,
            ("case", seeded.CaseId),
            ("action", seeded.ActionId),
            ("stay", stayId),
            ("currency", hotel.Currency),
            ("now", TestClock.Now),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return seeded;
    }
}
