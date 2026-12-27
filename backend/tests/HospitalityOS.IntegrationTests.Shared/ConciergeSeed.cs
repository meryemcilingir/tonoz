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
