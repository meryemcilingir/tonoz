using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;

/// <summary>
/// Runs every registered <see cref="PropertyJob"/> once: lists the (tenant, property) pairs with the platform role
/// (<c>hos_platform</c>, BYPASSRLS, but only two granted columns), then dispatches the job's command for each pair in its
/// own DI scope with that tenant and property as context — the command runs as <c>hos_app</c> under RLS (T4). One
/// property's failure is logged and does not stop the others.
/// </summary>
public sealed partial class PropertyJobRunner
{
    private readonly PlatformDataSource _platform;
    private readonly IServiceScopeFactory _scopes;
    private readonly IReadOnlyList<PropertyJob> _jobs;
    private readonly ILogger<PropertyJobRunner> _logger;

    internal PropertyJobRunner(PlatformDataSource platform, IServiceScopeFactory scopes, IEnumerable<PropertyJob> jobs, ILogger<PropertyJobRunner> logger)
    {
        _platform = platform;
        _scopes = scopes;
        _jobs = [.. jobs];
        _logger = logger;
    }

    /// <summary>The distinct periods of the jobs with their own interval (task 3.3).</summary>
    internal IReadOnlyList<TimeSpan> OwnIntervals => [.. _jobs.Where(job => !job.Manual && job.Interval is not null).Select(job => job.Interval!.Value).Distinct()];

    /// <summary>Runs the jobs of the shared interval (every job without its own).</summary>
    /// <returns>The number of properties each job failed for, by job name.</returns>
    public Task<IReadOnlyDictionary<string, int>> RunAsync(CancellationToken cancellationToken) =>
        RunAsync(job => !job.Manual && job.Interval is null, cancellationToken);

    /// <summary>Runs one job by name (tests, and the services of jobs with their own interval).</summary>
    public Task<IReadOnlyDictionary<string, int>> RunJobAsync(string name, CancellationToken cancellationToken) =>
        RunAsync(job => job.Name == name, cancellationToken);

    internal Task<IReadOnlyDictionary<string, int>> RunIntervalAsync(TimeSpan interval, CancellationToken cancellationToken) =>
        RunAsync(job => !job.Manual && job.Interval == interval, cancellationToken);

    private async Task<IReadOnlyDictionary<string, int>> RunAsync(Func<PropertyJob, bool> which, CancellationToken cancellationToken)
    {
        var failures = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var job in _jobs.Where(which))
        {
            failures[job.Name] = 0;
            foreach (var (tenantId, propertyId) in await PropertiesAsync(job, cancellationToken).ConfigureAwait(false))
            {
                if (!await RunForPropertyAsync(job, tenantId, propertyId, cancellationToken).ConfigureAwait(false))
                {
                    failures[job.Name]++;
                }
            }
        }

        return failures;
    }

    private async Task<List<(TenantId, PropertyId)>> PropertiesAsync(PropertyJob job, CancellationToken cancellationToken)
    {
        await using var connection = await _platform.DataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2100 // Schema and table come from the module registration, quoted.
        await using var command = new NpgsqlCommand(
            $"SELECT DISTINCT tenant_id, property_id FROM {MessagingSql.Quote(job.Schema)}.{MessagingSql.Quote(job.Table)}",
            connection);
#pragma warning restore CA2100
        var pairs = new List<(TenantId, PropertyId)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pairs.Add((new TenantId(reader.GetGuid(0)), new PropertyId(reader.GetGuid(1))));
        }

        return pairs;
    }

    private async Task<bool> RunForPropertyAsync(PropertyJob job, TenantId tenantId, PropertyId propertyId, CancellationToken cancellationToken)
    {
        using var logScope = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["TenantId"] = tenantId.ToString(),
            ["PropertyId"] = propertyId.ToString(),
            ["Job"] = job.Name,
        });

        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            services.GetRequiredService<TenantContext>().Set(tenantId, propertyId);
            services.GetRequiredService<CorrelationContext>().Set($"job:{job.Name}:{Guid.CreateVersion7():N}");
            var result = await job.Run(services.GetRequiredService<IDispatcher>(), cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                LogJobRefused(_logger, job.Name, result.Error.Code);
                return false;
            }

            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogJobFailed(_logger, exception, job.Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Scheduled job {Job} was refused for a property: {ErrorCode}")]
    private static partial void LogJobRefused(ILogger logger, string job, string errorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Scheduled job {Job} failed for a property")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, string job);
}
