using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;

public static class SchedulingServiceCollectionExtensions
{
    /// <summary>
    /// Scheduled per-property commands (task 1.3): the runner and, when <c>Scheduling:Enabled</c>, its background service.
    /// Modules add jobs with <see cref="AddPropertyJob{TCommand}"/>. Call after <c>AddMessaging()</c> (platform data source).
    /// </summary>
    public static IServiceCollection AddPropertyJobs(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(PlatformDataSource)))
        {
            throw new InvalidOperationException("Call AddMessaging() before AddPropertyJobs(): property jobs list properties with the platform data source.");
        }

        services.AddOptions<PropertyJobOptions>().Bind(configuration.GetSection(PropertyJobOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(provider => new PropertyJobRunner(
            provider.GetRequiredService<PlatformDataSource>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetServices<PropertyJob>(),
            provider.GetRequiredService<ILogger<PropertyJobRunner>>()));

        if (configuration.GetSection(PropertyJobOptions.SectionName).GetValue(nameof(PropertyJobOptions.Enabled), defaultValue: true))
        {
            services.AddHostedService<PropertyJobService>();
        }

        return services;
    }

    /// <summary>
    /// Runs <typeparamref name="TCommand"/> for every (tenant, property) pair found in <paramref name="schema"/>.<paramref name="table"/>.
    /// The module's migration must grant <c>hos_platform</c> <c>SELECT (tenant_id, property_id)</c> on that table — those
    /// two columns only.
    /// </summary>
    /// <remarks><paramref name="interval"/>: its own period instead of the shared <see cref="PropertyJobOptions.Interval"/> (task 3.3).</remarks>
    public static IServiceCollection AddPropertyJob<TCommand>(this IServiceCollection services, string name, string schema, string table, TimeSpan? interval = null)
        where TCommand : ICommand<Result>, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        services.AddSingleton(new PropertyJob(name, schema, table, (dispatcher, cancellationToken) => dispatcher.SendAsync(new TCommand(), cancellationToken), interval));
        return services;
    }

    /// <summary>
    /// Like <see cref="AddPropertyJob{TCommand}"/>, but never scheduled: it runs only when started by name
    /// (<see cref="PropertyJobRunner.RunJobAsync"/>) — a maintenance job such as a read-model rebuild (owner, 2026-12-26).
    /// </summary>
    public static IServiceCollection AddManualPropertyJob<TCommand>(this IServiceCollection services, string name, string schema, string table)
        where TCommand : ICommand<Result>, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        services.AddSingleton(new PropertyJob(name, schema, table, (dispatcher, cancellationToken) => dispatcher.SendAsync(new TCommand(), cancellationToken), Manual: true));
        return services;
    }
}
