using System.Collections.Concurrent;
using System.Diagnostics;
using HospitalityOS.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace HospitalityOS.Api.Tests;

/// <summary>
/// ADR-0022 §7: SignalR clients send their JWT — staff or guest — as the <c>access_token</c> query parameter, because
/// browsers cannot set headers on a WebSocket upgrade. The token must never be recorded: not in a log event (ASP.NET Core's
/// hosting log writes the full query string at Information) and not in a trace (the request span's <c>url.query</c>).
/// </summary>
[Collection(SerialHosts.Name)]
public sealed class SecretRedactionTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/hubs/ops/negotiate?negotiateVersion=1&access_token={0}")]
    [InlineData("/hubs/guest/negotiate?access_token={0}&negotiateVersion=1")]
    [InlineData("/api/guest/stay?access_token={0}")]
    public async Task Access_token_in_the_query_string_is_never_logged_or_traced(string pathAndQuery)
    {
        var secret = "eyJhbGciOiJIUzI1NiJ9.secret-" + Guid.NewGuid().ToString("N");
        var sink = new CapturingSink();
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        // Information for ASP.NET Core: the level at which its hosting log writes "Request starting … ?access_token=…".
        await using var api = new ApiFactory(
            database,
            configureServices: services => services.AddSingleton<ILogEventSink>(sink),
            settings: new Dictionary<string, string> { ["Serilog:MinimumLevel:Override:Microsoft.AspNetCore"] = "Information" });
        // Started under ApiFactory's lock: Program replaces Serilog's static bootstrap logger, so a host built while
        // another one starts would freeze that one's logger with this test's sink (and capture its events instead).
        await api.StartAsync();
        using var client = api.CreateHttpsClient();

        using var response = await client.PostAsync(new Uri(string.Format(System.Globalization.CultureInfo.InvariantCulture, pathAndQuery, secret), UriKind.Relative), null, Token);
        await Task.Delay(200, Token); // the request summary and the span complete after the response is written

        var path = pathAndQuery[..pathAndQuery.IndexOf('?', StringComparison.Ordinal)];
        var events = sink.Events.ToList();
        var requestSpans = spans.Where(span => span.GetTagItem("url.path") is string spanPath && spanPath == path).ToList();

        // The request was logged and traced at all — otherwise the absence of the secret would prove nothing.
        Assert.Contains(events, logEvent => logEvent.RenderMessage(System.Globalization.CultureInfo.InvariantCulture).Contains(path, StringComparison.Ordinal));
        Assert.NotEmpty(requestSpans);

        Assert.DoesNotContain(events, logEvent => Rendered(logEvent).Contains(secret, StringComparison.Ordinal));
        Assert.DoesNotContain(requestSpans, span => span.TagObjects.Any(tag => tag.Value?.ToString()?.Contains(secret, StringComparison.Ordinal) == true)
            || span.DisplayName.Contains(secret, StringComparison.Ordinal));
        Assert.Contains(events, logEvent => logEvent.RenderMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("access_token=[redacted]", StringComparison.Ordinal));
        Assert.All(requestSpans, span => Assert.Contains("access_token=[redacted]", span.GetTagItem("url.query") as string ?? string.Empty, StringComparison.Ordinal));
    }

    private static string Rendered(LogEvent logEvent) =>
        logEvent.RenderMessage(System.Globalization.CultureInfo.InvariantCulture) + " " + string.Join(" ", logEvent.Properties.Select(property => property.Value.ToString())) + " " + logEvent.Exception;

    private sealed class CapturingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}

/// <summary>
/// Tests that read the logging pipeline of their own host: they run alone, after the parallel ones, because Program
/// replaces Serilog's static bootstrap logger and a host starting at the same time (some tests start theirs without
/// ApiFactory's lock) would freeze another host's logger.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialHosts
{
    public const string Name = "Serial hosts";
}
