using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace HospitalityOS.Api.Observability;

/// <summary>
/// Serilog is the logging pipeline: structured JSON on stdout (one event per line, for <c>docker compose logs</c>)
/// and, through <c>writeToProviders</c>, the OpenTelemetry provider that exports logs via OTLP.
/// Levels are configured in the <c>Serilog</c> section of appsettings.
/// </summary>
internal static class SerilogSetup
{
    /// <summary>Logger used until the host is built, so startup failures are still logged.</summary>
    public static void CreateBootstrapLogger() =>
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console(new RenderedCompactJsonFormatter())
            .CreateBootstrapLogger();

    public static WebApplicationBuilder AddSerilogLogging(this WebApplicationBuilder builder)
    {
        // Serilog replaces the default providers; only providers added later (OpenTelemetry) receive its events.
        builder.Logging.ClearProviders();

        builder.Services.AddSerilog(
            (services, logger) => logger
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                // Last enricher: tokens in query strings never reach a sink (ADR-0022 §7).
                .Enrich.With<SecretRedactionEnricher>()
                .WriteTo.Console(new RenderedCompactJsonFormatter()),
            writeToProviders: true);

        return builder;
    }

    /// <summary>One summary event per HTTP request. Health probes are polled constantly and logged at Verbose.</summary>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options => options.GetLevel = (context, _, exception) =>
            exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
                ? LogEventLevel.Error
                : context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                    ? LogEventLevel.Verbose
                    : LogEventLevel.Information);
}
