using HospitalityOS.BuildingBlocks.Tenancy;
using Npgsql;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Messaging;

/// <summary>A claimed outbox row.</summary>
internal sealed record OutboxMessage(
    string Schema,
    Guid Id,
    long Sequence,
    TenantId TenantId,
    PropertyId? PropertyId,
    string Type,
    int SchemaVersion,
    string Payload,
    string? CorrelationId,
    Guid? CausationId,
    string ActorType,
    Guid? ActorId,
    DateTimeOffset OccurredAt,
    int Attempts);

/// <summary>
/// The processor's side of the outbox, as <c>hos_platform</c> (reads across tenants). Claiming marks due messages
/// <c>Processing</c> with a lease in a short transaction using <c>FOR UPDATE SKIP LOCKED</c>, so parallel processors
/// never take the same message, and a processor that dies leaves messages that become claimable when the lease ends.
/// </summary>
internal sealed class OutboxStore(PlatformDataSource platform)
{
    public async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(
        string schema,
        DateTimeOffset now,
        int batchSize,
        TimeSpan lease,
        CancellationToken cancellationToken)
    {
        var table = $"{MessagingSql.Quote(schema)}.outbox_messages";
        await using var connection = await platform.DataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2100 // Schema from the module registration, quoted; values are parameters.
        await using var command = new NpgsqlCommand(
            $"""
            WITH due AS (
                SELECT id FROM {table}
                WHERE (status = 'Pending' AND next_attempt_at <= @now) OR (status = 'Processing' AND locked_until <= @now)
                ORDER BY sequence
                LIMIT @batch_size
                FOR UPDATE SKIP LOCKED
            )
            UPDATE {table} AS message
            SET status = 'Processing', locked_until = @locked_until, attempts = message.attempts + 1
            FROM due
            WHERE message.id = due.id
            RETURNING message.id, message.sequence, message.tenant_id, message.property_id, message.type, message.schema_version,
                      message.payload::text, message.correlation_id, message.causation_id, message.actor_type, message.actor_id,
                      message.occurred_at, message.attempts
            """,
            connection);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("batch_size", batchSize);
        command.Parameters.AddWithValue("locked_until", now + lease);

        var messages = new List<OutboxMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            messages.Add(new OutboxMessage(
                schema,
                reader.GetGuid(0),
                reader.GetInt64(1),
                new TenantId(reader.GetGuid(2)),
                reader.IsDBNull(3) ? null : new PropertyId(reader.GetGuid(3)),
                reader.GetString(4),
                reader.GetInt32(5),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetGuid(8),
                reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetGuid(10),
                reader.GetFieldValue<DateTimeOffset>(11),
                reader.GetInt32(12)));
        }

        return [.. messages.OrderBy(message => message.Sequence)];
    }

    public Task MarkProcessedAsync(OutboxMessage message, DateTimeOffset now, CancellationToken cancellationToken) =>
        ExecuteAsync(
            message.Schema,
            "UPDATE {0} SET status = 'Processed', processed_at = @now, locked_until = NULL, last_error = NULL WHERE id = @id",
            cancellationToken,
            ("id", message.Id),
            ("now", now));

    /// <summary>Back to <c>Pending</c> at <paramref name="nextAttemptAt"/>, or <c>Failed</c> when <paramref name="nextAttemptAt"/> is null.</summary>
    public Task MarkFailedAttemptAsync(OutboxMessage message, string error, DateTimeOffset? nextAttemptAt, CancellationToken cancellationToken) =>
        nextAttemptAt is { } next
            ? ExecuteAsync(
                message.Schema,
                "UPDATE {0} SET status = 'Pending', next_attempt_at = @next, locked_until = NULL, last_error = @error WHERE id = @id",
                cancellationToken,
                ("id", message.Id),
                ("next", next),
                ("error", error))
            : ExecuteAsync(
                message.Schema,
                "UPDATE {0} SET status = 'Failed', locked_until = NULL, last_error = @error WHERE id = @id",
                cancellationToken,
                ("id", message.Id),
                ("error", error));

    /// <summary>
    /// Claimed messages the processor did not finish (it is stopping) go back to <c>Pending</c>, due as before; the
    /// interrupted attempt is not counted, since it is not a failure of the message.
    /// </summary>
    public Task ReleaseAsync(string schema, Guid[] ids, CancellationToken cancellationToken) =>
        ExecuteAsync(
            schema,
            "UPDATE {0} SET status = 'Pending', locked_until = NULL, attempts = GREATEST(attempts - 1, 0) WHERE id = ANY(@ids) AND status = 'Processing'",
            cancellationToken,
            ("ids", ids));

    private async Task ExecuteAsync(string schema, string sqlFormat, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var connection = await platform.DataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2100 // Constant SQL with the quoted schema of a registered module.
        await using var command = new NpgsqlCommand(string.Format(System.Globalization.CultureInfo.InvariantCulture, sqlFormat, $"{MessagingSql.Quote(schema)}.outbox_messages"), connection);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
