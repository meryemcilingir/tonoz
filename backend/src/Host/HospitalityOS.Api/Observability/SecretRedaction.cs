using System.Diagnostics;
using System.Text.RegularExpressions;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using Serilog.Core;
using Serilog.Events;

namespace HospitalityOS.Api.Observability;

/// <summary>
/// Keeps bearer tokens out of logs and traces (ADR-0022 §7). Browsers cannot set headers on a WebSocket upgrade, so the
/// realtime hubs take the access token — staff or guest JWT — as the <c>access_token</c> query parameter. ASP.NET Core's
/// hosting log ("Request starting … ?access_token=…") and the request span's <c>url.query</c> would otherwise record it.
/// </summary>
internal static partial class SecretRedaction
{
    public const string Redacted = "[redacted]";

    /// <summary><paramref name="text"/> with the value of every <c>access_token</c> parameter replaced.</summary>
    public static string Redact(string text) =>
        text.Contains(JwtAuthenticationSetup.AccessTokenQueryParameter, StringComparison.OrdinalIgnoreCase)
            ? AccessTokenParameter().Replace(text, "${name}" + Redacted)
            : text;

    /// <summary>The request's query string for a trace, redacted; <see langword="null"/> when there is none.</summary>
    public static string? QueryForTrace(QueryString query) => query.HasValue ? Redact(query.Value!) : null;

    /// <summary>Sets the span's <c>url.query</c> to the redacted query (OpenTelemetry's own redaction is not relied on).</summary>
    public static void EnrichRequestSpan(Activity activity, HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(request);
        if (QueryForTrace(request.QueryString) is { } query)
        {
            activity.SetTag("url.query", query);
        }

        foreach (var (key, value) in activity.TagObjects.ToList())
        {
            if (value is string text && Redact(text) is var redacted && redacted != text)
            {
                activity.SetTag(key, redacted);
            }
        }
    }

    // "access_token=<value>" at the start, after ?, &, whitespace or a quote; the value runs to the next separator.
    [GeneratedRegex(@"(?<name>(?:^|[?&\s""'])access_token=)[^&\s""']*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccessTokenParameter();
}

/// <summary>
/// Serilog enricher that redacts <c>access_token</c> values in every string property — including the hosting log's
/// <c>QueryString</c> — before any sink (console, OpenTelemetry) sees the event.
/// </summary>
internal sealed class SecretRedactionEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        foreach (var (name, value) in logEvent.Properties.ToList())
        {
            if (Redact(value) is { } redacted)
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, redacted));
            }
        }
    }

    /// <summary>The value with secrets redacted, or <see langword="null"/> when nothing had to change.</summary>
    private static LogEventPropertyValue? Redact(LogEventPropertyValue value) => value switch
    {
        ScalarValue { Value: string text } when SecretRedaction.Redact(text) is var redacted && redacted != text => new ScalarValue(redacted),
        SequenceValue sequence when sequence.Elements.Select(Redact).ToList() is var elements && elements.Any(element => element is not null) =>
            new SequenceValue(sequence.Elements.Select((element, index) => elements[index] ?? element)),
        StructureValue structure when structure.Properties.Select(property => Redact(property.Value)).ToList() is var values && values.Any(item => item is not null) =>
            new StructureValue(structure.Properties.Select((property, index) => new LogEventProperty(property.Name, values[index] ?? property.Value)), structure.TypeTag),
        _ => null,
    };
}
