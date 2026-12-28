using System.Collections.Concurrent;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Messaging;

/// <summary>
/// Delivers one outbox message to each of its consumers, each in its own DI scope and unit of work, as the application
/// role <c>hos_app</c> with the message's tenant context restored (rule T4). The inbox row (rule E2) is inserted in the
/// consumer's transaction first: a duplicate delivery inserts nothing and is skipped, a failure rolls back both.
/// </summary>
internal sealed partial class IntegrationEventDispatcher(
    IServiceScopeFactory scopes,
    MessagingRegistry registry,
    IClock clock,
    ILogger<IntegrationEventDispatcher> logger)
{
    /// <returns>The consumers that failed, with their exception; empty when every consumer succeeded or was skipped.</returns>
    public async Task<IReadOnlyList<(string Consumer, Exception Error)>> DeliverAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var failures = new List<(string, Exception)>();
        foreach (var consumer in registry.ConsumersOf(message.Type))
        {
            using var logScope = logger.BeginScope(new Dictionary<string, object?>
            {
                ["TenantId"] = message.TenantId.ToString(),
                ["PropertyId"] = message.PropertyId?.ToString(),
                ["CorrelationId"] = message.CorrelationId,
                ["EventId"] = message.Id,
                ["EventType"] = message.Type,
                ["Consumer"] = consumer.Name,
            });

            try
            {
                if (await DeliverAsync(message, consumer, cancellationToken).ConfigureAwait(false))
                {
                    LogHandled(logger, message.Type, consumer.Name);
                }
                else
                {
                    LogDuplicate(logger, message.Type, consumer.Name);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogConsumerFailed(logger, exception, message.Type, consumer.Name, message.Attempts);
                failures.Add((consumer.Name, exception));
            }
        }

        return failures;
    }

    private async Task<bool> DeliverAsync(OutboxMessage message, ConsumerRegistration consumer, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<TenantContext>().Set(message.TenantId, message.PropertyId);
        var correlation = services.GetRequiredService<CorrelationContext>();
        if (message.CorrelationId is { } correlationId)
        {
            correlation.Set(correlationId);
        }

        correlation.SetCausation(message.Id);

        // ADR-0035 §5 (AU2): an event an automation caused passes its execution on to what its consumers publish.
        if (message.ActorType == AutomationActor.ActorType && message.ActorId is { } execution)
        {
            services.GetRequiredService<AutomationActor>().Set(execution);
        }

        var session = services.GetRequiredService<DbSession>();
        await using var transaction = await session.BeginAsync(TransactionMode.ReadWrite, cancellationToken).ConfigureAwait(false);

#pragma warning disable CA2100 // Schema from the module registration, quoted; values are parameters.
        await using (var inbox = new NpgsqlCommand(
            $"""
            INSERT INTO {MessagingSql.Quote(consumer.InboxSchema)}.inbox_messages (event_id, consumer, tenant_id, processed_at)
            VALUES (@event_id, @consumer, @tenant_id, @processed_at)
            ON CONFLICT (event_id, consumer) DO NOTHING
            """,
            session.Connection,
            session.CurrentTransaction))
#pragma warning restore CA2100
        {
            inbox.Parameters.AddWithValue("event_id", message.Id);
            inbox.Parameters.AddWithValue("consumer", consumer.Name);
            inbox.Parameters.AddWithValue("tenant_id", message.TenantId.Value);
            inbox.Parameters.AddWithValue("processed_at", clock.UtcNow);
            if (await inbox.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                return false;
            }
        }

        var context = new IntegrationEventContext(
            message.Id,
            message.Type,
            message.SchemaVersion,
            message.TenantId,
            message.PropertyId,
            message.CorrelationId,
            message.CausationId,
            message.ActorType,
            message.ActorId,
            message.OccurredAt);
        await ConsumerInvoker.For(consumer.EventType).InvokeAsync(services, consumer.HandlerType, message.Payload, context, cancellationToken)
            .ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "{EventType} handled by {Consumer}")]
    private static partial void LogHandled(ILogger logger, string eventType, string consumer);

    [LoggerMessage(Level = LogLevel.Information, Message = "{EventType} already handled by {Consumer}; duplicate delivery skipped")]
    private static partial void LogDuplicate(ILogger logger, string eventType, string consumer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{EventType} failed in {Consumer} (attempt {Attempt})")]
    private static partial void LogConsumerFailed(ILogger logger, Exception exception, string eventType, string consumer, int attempt);
}

/// <summary>Typed bridge from a stored payload to <see cref="IIntegrationEventHandler{TEvent}"/>; built once per event type.</summary>
internal abstract class ConsumerInvoker
{
    private static readonly ConcurrentDictionary<Type, ConsumerInvoker> _invokers = new();

    public static ConsumerInvoker For(Type eventType) =>
        _invokers.GetOrAdd(eventType, static type => (ConsumerInvoker)Activator.CreateInstance(typeof(ConsumerInvoker<>).MakeGenericType(type))!);

    public abstract Task InvokeAsync(IServiceProvider services, Type handlerType, string payload, IntegrationEventContext context, CancellationToken cancellationToken);
}

internal sealed class ConsumerInvoker<TEvent> : ConsumerInvoker
    where TEvent : class, IIntegrationEvent
{
    public override Task InvokeAsync(IServiceProvider services, Type handlerType, string payload, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        var handler = (IIntegrationEventHandler<TEvent>)services.GetRequiredService(handlerType);
        var integrationEvent = JsonSerializer.Deserialize<TEvent>(payload, OutboxPublisher.Json)
            ?? throw new InvalidOperationException($"Outbox payload of {context.EventType} ({context.EventId}) is null.");
        return handler.HandleAsync(integrationEvent, context, cancellationToken);
    }
}
