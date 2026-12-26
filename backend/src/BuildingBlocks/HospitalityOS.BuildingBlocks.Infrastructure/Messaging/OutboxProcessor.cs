using HospitalityOS.BuildingBlocks.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Messaging;

/// <summary>
/// One pass over one outbox, or over every registered outbox (messaging-and-consistency.md §3): claim due messages,
/// deliver each to its consumers, then mark it <c>Processed</c>, or schedule a retry with exponential backoff and jitter,
/// or — after <see cref="OutboxOptions.MaxAttempts"/> — mark it <c>Failed</c> (rule E3). Safe to run in parallel: the
/// background service runs one pass loop per outbox (<see cref="OutboxProcessorService"/>).
/// </summary>
public sealed partial class OutboxProcessor
{
    private readonly OutboxStore _store;
    private readonly IntegrationEventDispatcher _dispatcher;
    private readonly MessagingRegistry _registry;
    private readonly IOptions<OutboxOptions> _options;
    private readonly IClock _clock;
    private readonly ILogger<OutboxProcessor> _logger;

    internal OutboxProcessor(
        OutboxStore store,
        IntegrationEventDispatcher dispatcher,
        MessagingRegistry registry,
        IOptions<OutboxOptions> options,
        IClock clock,
        ILogger<OutboxProcessor> logger)
    {
        _store = store;
        _dispatcher = dispatcher;
        _registry = registry;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>One pass over every registered outbox, one after the other (tests and tools drive the processor this way).</summary>
    /// <returns>The number of messages claimed (processed, retried or failed) in this pass.</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var claimed = 0;
        foreach (var schema in _registry.OutboxSchemas)
        {
            claimed += await ProcessBatchAsync(schema, cancellationToken).ConfigureAwait(false);
        }

        return claimed;
    }

    /// <summary>One pass over the outbox of <paramref name="schema"/>: at most one batch, in publication order.</summary>
    /// <returns>The number of messages claimed (processed, retried or failed) in this pass.</returns>
    public async Task<int> ProcessBatchAsync(string schema, CancellationToken cancellationToken)
    {
        var options = _options.Value;
        var messages = await _store.ClaimAsync(schema, _clock.UtcNow, options.BatchSize, options.LeaseDuration, cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            IReadOnlyList<(string Consumer, Exception Error)> failures;
            try
            {
                failures = await _dispatcher.DeliverAsync(message, cancellationToken).ConfigureAwait(false);
                if (failures.Count == 0)
                {
                    await _store.MarkProcessedAsync(message, _clock.UtcNow, cancellationToken).ConfigureAwait(false);
                    continue;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Stopping (a deploy, a restart): hand the unfinished part of the batch back at once instead of leaving it
                // claimed until the lease ends — another instance, or this one after the restart, takes it right away.
                // A consumer that had already committed sees the message again and skips it (inbox).
                await _store.ReleaseAsync(schema, [.. messages.Skip(index).Select(unfinished => unfinished.Id)], CancellationToken.None).ConfigureAwait(false);
                LogReleased(_logger, messages.Count - index, schema);
                throw;
            }

            var error = string.Join(
                Environment.NewLine,
                failures.Select(failure => $"{failure.Consumer}: {failure.Error.GetType().Name}: {failure.Error.Message}"));
            var exhausted = message.Attempts >= options.MaxAttempts;
            var nextAttempt = exhausted ? (DateTimeOffset?)null : _clock.UtcNow + Backoff(message.Attempts, options);
            // Recorded even while stopping (a short write): the attempt really failed, and the message must not stay claimed.
            await _store.MarkFailedAttemptAsync(message, Truncate(error, 4000), nextAttempt, CancellationToken.None).ConfigureAwait(false);
            if (exhausted)
            {
                LogFailed(_logger, message.Type, message.Id, message.Attempts);
            }
        }

        return messages.Count;
    }

    /// <summary><c>min(base × 2^(attempt − 1), max)</c> plus up to 20 % random jitter, so retries of many messages spread out.</summary>
    internal static TimeSpan Backoff(int attempt, OutboxOptions options)
    {
        var exponential = options.BaseBackoff.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1));
        var delay = Math.Min(exponential, options.MaxBackoff.TotalMilliseconds);
#pragma warning disable CA5394 // Jitter, not security.
        return TimeSpan.FromMilliseconds(delay * (1 + (0.2 * Random.Shared.NextDouble())));
#pragma warning restore CA5394
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping: {Count} claimed messages of {Schema} released for the next processor")]
    private static partial void LogReleased(ILogger logger, int count, string schema);

    [LoggerMessage(Level = LogLevel.Error, Message = "{EventType} {EventId} failed after {Attempts} attempts; it is Failed and waits for a replay")]
    private static partial void LogFailed(ILogger logger, string eventType, Guid eventId, int attempts);
}
