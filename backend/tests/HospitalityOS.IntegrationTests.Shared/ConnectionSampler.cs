using System.Text;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// Counts the client connections of the run's container (every role, its own excluded) on one dedicated, unpooled
/// superuser connection, and samples the count in the background to record the run's peak.
/// </summary>
internal sealed class ConnectionSampler : IAsyncDisposable
{
    private const string CountSql =
        "SELECT count(*)::int FROM pg_stat_activity WHERE backend_type = 'client backend' AND pid <> pg_backend_pid()";

    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(250);

    private readonly NpgsqlConnection _connection;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _peak;

    private ConnectionSampler(NpgsqlConnection connection) => _connection = connection;

    public static async Task<ConnectionSampler> StartAsync(string superuserConnectionString)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(superuserConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        var sampler = new ConnectionSampler(connection);
        sampler._loop = sampler.SampleAsync(sampler._stop.Token);
        return sampler;
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(CountSql, _connection);
            var count = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
            _peak = Math.Max(_peak, count);
            return count;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>The connections still open (role, application, state, last query), for the leak message.</summary>
    public async Task<string> DescribeAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT usename, application_name, state, left(query, 120)
                FROM pg_stat_activity
                WHERE backend_type = 'client backend' AND pid <> pg_backend_pid()
                ORDER BY usename, state
                """,
                _connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var text = new StringBuilder();
            while (await reader.ReadAsync(cancellationToken))
            {
                text.Append("  ").Append(reader.IsDBNull(0) ? "?" : reader.GetString(0))
                    .Append(" | ").Append(reader.IsDBNull(1) ? string.Empty : reader.GetString(1))
                    .Append(" | ").Append(reader.IsDBNull(2) ? "?" : reader.GetString(2))
                    .Append(" | ").AppendLine(reader.IsDBNull(3) ? string.Empty : reader.GetString(3));
            }

            return text.ToString();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Stops sampling and returns the highest count seen.</summary>
    public async Task<int> StopAsync()
    {
        await _stop.CancelAsync();
        if (_loop is not null)
        {
            await _loop;
        }

        return _peak;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        await _connection.DisposeAsync();
        _stop.Dispose();
        _lock.Dispose();
    }

    private async Task SampleAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await CountAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopped.
        }
        catch (NpgsqlException)
        {
            // The container is going away; the peak so far stands.
        }
    }
}
