using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;

/// <summary>
/// Runs <see cref="PropertyJobRunner"/> at start and then every <see cref="PropertyJobOptions.Interval"/> (Q9:
/// <c>BackgroundService</c> + <c>PeriodicTimer</c>); jobs with their own interval (task 3.3) on a timer of their own. A
/// failed run is logged and retried at the next tick.
/// </summary>
internal sealed partial class PropertyJobService(PropertyJobRunner runner, IOptions<PropertyJobOptions> options, ILogger<PropertyJobService> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(
            [
                LoopAsync(options.Value.Interval, runner.RunAsync, stoppingToken),
                .. runner.OwnIntervals.Select(interval => LoopAsync(interval, cancellationToken => runner.RunIntervalAsync(interval, cancellationToken), stoppingToken)),
            ]);

    private async Task LoopAsync(TimeSpan interval, Func<CancellationToken, Task<IReadOnlyDictionary<string, int>>> run, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await run(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogRunFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Scheduled property jobs failed; retrying at the next interval")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);
}
