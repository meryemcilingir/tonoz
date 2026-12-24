using HospitalityOS.BuildingBlocks.Dispatching;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace HospitalityOS.Api.Observability;

/// <summary>
/// Traces, metrics and logs exported via OTLP. The exporter is enabled only when
/// OTEL_EXPORTER_OTLP_ENDPOINT is set (Docker Compose points it at the Aspire Dashboard).
/// Logs reach the OpenTelemetry provider through Serilog (<see cref="SerilogSetup"/>, <c>writeToProviders</c>).
/// </summary>
internal static class OpenTelemetrySetup
{
    private const string ServiceName = "hospitality-os-api";

    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                {
                    // Probes are polled every few seconds; tracing them would drown real requests.
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);

                    // The hubs' access_token query parameter never reaches a trace (ADR-0022 §7).
                    options.EnrichWithHttpRequest = SecretRedaction.EnrichRequestSpan;
                })
                .AddHttpClientInstrumentation()
                .AddSource(DispatcherDiagnostics.ActivitySourceName)
                .AddSource("Npgsql"))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("Npgsql"));

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }

        return builder;
    }
}
