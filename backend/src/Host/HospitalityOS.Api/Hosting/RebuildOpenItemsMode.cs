using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Simulation;

namespace HospitalityOS.Api.Hosting;

/// <summary>
/// The API's one-shot <c>rebuild-open-items</c> process mode (<c>dotnet HospitalityOS.Api.dll rebuild-open-items</c>, or
/// <c>Host:Mode=RebuildOpenItems</c>): rebuilds the shift handover's open items of every property from the current state
/// of GuestServices, Dining, Billing and Maintenance (owner, 2026-12-26; ADR-0031 amendment) and exits — 0 when every
/// property was rebuilt, 1 otherwise. A maintenance job, not run time: it runs after <c>migrate</c> (deployment.md) and
/// as the application role per property (T4); the host is never started, so no consumer, job or endpoint runs beside it.
/// Running it again changes nothing.
/// </summary>
internal static partial class RebuildOpenItemsMode
{
    public const string Verb = "rebuild-open-items";
    public const string RebuildOpenItems = SeedDemoMode.RebuildOpenItems;

    /// <summary>The job the mode runs (Notifications' manual property job).</summary>
    public const string JobName = "notifications.rebuild-open-items";

    /// <summary>Turns the <c>rebuild-open-items</c> verb into the configuration value <c>Host:Mode=RebuildOpenItems</c>.</summary>
    public static string[] NormalizeArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return [.. args.Select(argument => string.Equals(argument, Verb, StringComparison.OrdinalIgnoreCase) ? $"--{SeedDemoMode.ModeKey}={RebuildOpenItems}" : argument)];
    }

    /// <summary><see langword="true"/> when this process is the rebuild mode. Call before any service registration.</summary>
    public static bool Configure(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return string.Equals(builder.Configuration[SeedDemoMode.ModeKey], RebuildOpenItems, StringComparison.Ordinal);
    }

    /// <summary>Runs the rebuild for every property without starting the host. Returns the process exit code.</summary>
    public static async Task<int> RunAsync(WebApplication app, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RebuildOpenItemsMode).FullName!);
        var failures = await app.Services.GetRequiredService<PropertyJobRunner>().RunJobAsync(JobName, cancellationToken).ConfigureAwait(false);
        if (!failures.TryGetValue(JobName, out var failed))
        {
            throw new InvalidOperationException($"The job {JobName} is not registered.");
        }

        if (failed > 0)
        {
            LogFailed(logger, failed);
            return 1;
        }

        LogDone(logger);
        return 0;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Open items rebuilt for every property")]
    private static partial void LogDone(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Open items could not be rebuilt for {Count} properties; run the mode again")]
    private static partial void LogFailed(ILogger logger, int count);
}
