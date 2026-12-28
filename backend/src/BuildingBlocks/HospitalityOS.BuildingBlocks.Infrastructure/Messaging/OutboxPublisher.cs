using System.Text.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Npgsql;
using NpgsqlTypes;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Messaging;

/// <summary>
/// Rule E1: inserts the event into its module's outbox on the unit of work's connection and transaction, with the
/// full envelope (E4), and queues a <c>NOTIFY</c> that PostgreSQL delivers only on commit — a rolled-back command
/// publishes nothing.
/// </summary>
internal sealed class OutboxPublisher(
    DbSession session,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    AutomationActor automation,
    MessagingRegistry registry,
    IClock clock,
    PlatformClock platformClock)
    : IIntegrationEventPublisher
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Guid> PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var transaction = session.CurrentTransaction;
        if (transaction is null || session.IsTenantless)
        {
            throw new InvalidOperationException("Integration events are published inside a tenant unit of work (rule E1).");
        }

        var tenantId = tenantContext.RequireTenantId();
        var schema = registry.OutboxSchemaFor(TEvent.EventType);
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7(now);
        // ADR-0035 §5: what an automation caused carries its execution — also through other modules' consumers (AU2).
        var (actorType, actorId) = automation.ExecutionId is { } execution
            ? (AutomationActor.ActorType, (Guid?)execution)
            : currentUser.UserId is { } user ? ("Staff", (Guid?)user.Value) : ("System", null);

#pragma warning disable CA2100 // The schema comes from the registry (module registration), quoted; values are parameters.
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO {MessagingSql.Quote(schema)}.outbox_messages
                (id, tenant_id, property_id, type, schema_version, payload, correlation_id, causation_id, actor_type, actor_id,
                 occurred_at, status, attempts, next_attempt_at)
            VALUES (@id, @tenant_id, @property_id, @type, @schema_version, @payload, @correlation_id, @causation_id, @actor_type, @actor_id,
                    @occurred_at, 'Pending', 0, @due_at);
            SELECT pg_notify('{MessagingSql.NotificationChannel}', @schema);
            """,
            session.Connection,
            transaction);
#pragma warning restore CA2100
        // Due on platform time (ADR-0032): a simulated tenant's clock may run ahead; the processor checks with platform time.
        command.Parameters.AddWithValue("due_at", platformClock.UtcNow);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("tenant_id", tenantId.Value);
        command.Parameters.AddWithValue("property_id", (object?)tenantContext.PropertyId?.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("type", TEvent.EventType);
        command.Parameters.AddWithValue("schema_version", TEvent.SchemaVersion);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(integrationEvent, Json));
        command.Parameters.AddWithValue("correlation_id", (object?)correlation.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("causation_id", (object?)correlation.CausationId ?? DBNull.Value);
        command.Parameters.AddWithValue("actor_type", actorType);
        command.Parameters.AddWithValue("actor_id", (object?)actorId ?? DBNull.Value);
        command.Parameters.AddWithValue("occurred_at", now);
        command.Parameters.AddWithValue("schema", schema);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        return id;
    }
}
