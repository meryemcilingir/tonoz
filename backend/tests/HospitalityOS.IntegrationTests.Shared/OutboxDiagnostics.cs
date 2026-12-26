using System.Globalization;
using System.Text;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// What the messaging layer was doing when a test waited in vain for an event's effect (e.g. "the folio was not opened"):
/// the outbox rows that mention <c>needle</c> (status, attempts, due time, lease, last error) and their inbox entries,
/// each outbox's backlog and lag (the oldest due message: how far the loop is behind), and the LISTEN side (connections
/// listening on <c>hos_outbox</c>, the notification queue). Read as superuser, across tenants; for failure messages only.
/// </summary>
public static class OutboxDiagnostics
{
    public static async Task<string> DescribeAsync(string superuserConnectionString, string needle, DateTimeOffset runNow, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        try
        {
            await using var connection = new NpgsqlConnection(superuserConnectionString);
            await connection.OpenAsync(cancellationToken);
            var dbNow = await ScalarAsync<DateTime>(connection, "SELECT now()", cancellationToken);
            text.AppendLine(CultureInfo.InvariantCulture, $"--- outbox diagnostics for '{needle}' (database now {dbNow:O}, run clock {runNow:O})");

            var events = new List<Guid>();
            foreach (var schema in await SchemasAsync(connection, "outbox_messages", cancellationToken))
            {
                var table = $"\"{schema}\".outbox_messages";
                await using (var rows = new NpgsqlCommand(
                    $"""
                    SELECT id, type, status, attempts, occurred_at, next_attempt_at, locked_until, processed_at, left(last_error, 300)
                    FROM {table} WHERE payload::text LIKE '%' || @needle || '%' ORDER BY sequence
                    """,
                    connection))
                {
                    rows.Parameters.AddWithValue("needle", needle);
                    await using var reader = await rows.ExecuteReaderAsync(cancellationToken);
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        events.Add(reader.GetGuid(0));
                        text.AppendLine(CultureInfo.InvariantCulture, $"{schema}: {reader.GetString(1)} {reader.GetGuid(0)} {reader.GetString(2)} attempts={reader.GetInt32(3)} occurred={At(reader, 4)} due={At(reader, 5)} lease={At(reader, 6)} processed={At(reader, 7)} error={(reader.IsDBNull(8) ? "-" : reader.GetString(8))}");
                    }
                }

                await using var backlog = new NpgsqlCommand(
                    $"""
                    SELECT count(*) FILTER (WHERE status = 'Pending' AND next_attempt_at <= now()),
                           count(*) FILTER (WHERE status = 'Processing'),
                           max(locked_until) FILTER (WHERE status = 'Processing'),
                           now() - min(next_attempt_at) FILTER (WHERE status = 'Pending' AND next_attempt_at <= now())
                    FROM {table} WHERE status IN ('Pending', 'Processing')
                    """,
                    connection);
                await using var summary = await backlog.ExecuteReaderAsync(cancellationToken);
                if (await summary.ReadAsync(cancellationToken) && (summary.GetInt64(0) > 0 || summary.GetInt64(1) > 0))
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"{schema} backlog: due={summary.GetInt64(0)} claimed={summary.GetInt64(1)} latest lease={At(summary, 2)} lag={(summary.IsDBNull(3) ? "-" : summary.GetTimeSpan(3).ToString("c", CultureInfo.InvariantCulture))}");
                }
            }

            if (events.Count == 0)
            {
                text.AppendLine("no outbox row mentions it (the event was never published, or already deleted)");
            }

            foreach (var schema in await SchemasAsync(connection, "inbox_messages", cancellationToken))
            {
                await using var inbox = new NpgsqlCommand($"SELECT event_id, consumer, processed_at FROM \"{schema}\".inbox_messages WHERE event_id = ANY(@ids)", connection);
                inbox.Parameters.AddWithValue("ids", events.ToArray());
                await using var reader = await inbox.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"{schema} inbox: {reader.GetGuid(0)} handled by {reader.GetString(1)} at {At(reader, 2)}");
                }
            }

            var listeners = await ScalarAsync<long>(connection, "SELECT count(*) FROM pg_stat_activity WHERE query ILIKE 'LISTEN hos_outbox%'", cancellationToken);
            var queue = await ScalarAsync<double>(connection, "SELECT pg_notification_queue_usage()", cancellationToken);
            text.AppendLine(CultureInfo.InvariantCulture, $"listening connections (one per processing host): {listeners}; notification queue usage: {queue:P1}");
        }
        catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"(diagnostics failed: {exception.Message})");
        }

        return text.ToString();
    }

    private static async Task<List<string>> SchemasAsync(NpgsqlConnection connection, string table, CancellationToken cancellationToken)
    {
        var schemas = new List<string>();
        await using var command = new NpgsqlCommand("SELECT table_schema FROM information_schema.tables WHERE table_name = @table ORDER BY 1", connection);
        command.Parameters.AddWithValue("table", table);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            schemas.Add(reader.GetString(0));
        }

        return schemas;
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static string At(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? "-" : reader.GetFieldValue<DateTimeOffset>(ordinal).ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
}
