using System.Reflection;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>Health check name of the outbox (readiness, tag supplied by the host).</summary>
    public const string HealthCheckName = "outbox";

    /// <summary>
    /// Outbox/inbox messaging (ADR-0003, task 0.8): the publisher, the platform-role data source
    /// (<c>ConnectionStrings:Platform</c>, role <c>hos_platform</c>; required — fail closed), the processor and, when
    /// <c>Messaging:Outbox:Enabled</c>, its background service. Modules add their schema with
    /// <see cref="AddModuleMessaging"/>. Call after <c>AddPersistence()</c>.
    /// </summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringNames.Platform);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"Connection string '{ConnectionStringNames.Platform}' (role hos_platform) is not configured.");
        }

        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        // A factory, not an instance: the container disposes only what it created, so the pool closes with the host.
        services.TryAddSingleton(_ => new PlatformDataSource(connectionString));
        services.TryAddSingleton(provider => new MessagingRegistry(provider.GetServices<ModuleMessagingRegistration>()));
        services.TryAddPlatformClock();
        services.TryAddScoped<IIntegrationEventPublisher, OutboxPublisher>();
        services.TryAddSingleton<OutboxStore>();
        services.TryAddSingleton<IntegrationEventDispatcher>();
        services.TryAddSingleton<IOutboxAdministration, OutboxAdministration>();
        services.TryAddSingleton(provider => new OutboxProcessor(
            provider.GetRequiredService<OutboxStore>(),
            provider.GetRequiredService<IntegrationEventDispatcher>(),
            provider.GetRequiredService<MessagingRegistry>(),
            provider.GetRequiredService<IOptions<OutboxOptions>>(),
            provider.GetRequiredService<IClock>(),
            provider.GetRequiredService<ILogger<OutboxProcessor>>()));

        if (configuration.GetSection(OutboxOptions.SectionName).GetValue(nameof(OutboxOptions.Enabled), defaultValue: true))
        {
            services.AddHostedService<OutboxProcessorService>();
        }

        return services;
    }

    /// <summary>Adds the outbox readiness check (Degraded on lag or failed messages, never Unhealthy).</summary>
    public static IHealthChecksBuilder AddOutboxHealthCheck(this IHealthChecksBuilder builder, params string[] tags)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddCheck<OutboxHealthCheck>(HealthCheckName, HealthStatus.Degraded, tags, TimeSpan.FromSeconds(3));
    }

    /// <summary>
    /// Registers a module's messaging: its schema's outbox (if it publishes; the migration calls <c>CreateOutbox</c>)
    /// and the integration event handlers of <paramref name="consumerAssembly"/>, deduplicated by the schema's inbox (the
    /// migration calls <c>CreateInbox</c>).
    /// </summary>
    public static IServiceCollection AddModuleMessaging(this IServiceCollection services, string schema, bool hasOutbox, Assembly? consumerAssembly)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.AddSingleton(new ModuleMessagingRegistration(schema, hasOutbox, consumerAssembly));
        if (consumerAssembly is not null)
        {
            foreach (var consumer in MessagingRegistry.FindConsumers(consumerAssembly, schema))
            {
                services.TryAddScoped(consumer.HandlerType);
            }
        }

        return services;
    }
}
