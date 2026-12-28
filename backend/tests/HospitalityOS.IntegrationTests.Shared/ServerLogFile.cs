using System.Globalization;
using System.Reflection;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// The in-process API's log as a file, for a failed CI run (owner's v0.4 review): with <c>HOS_TEST_SERVER_LOG_DIR</c>
/// set, every test host of the assembly appends its Serilog events — the same rendered compact JSON the API writes to
/// stdout — to <c>&lt;dir&gt;/&lt;test assembly&gt;.log</c>, each line marked with the host's number (<c>"host"</c>), so
/// two hosts' events can be told apart. Picked up by the API's <c>ReadFrom.Services</c>; not registered without the
/// variable. Test hosts' stdout is not kept by the test platform, so this file is the only server log of a run.
/// </summary>
public sealed class ServerLogFile : ILogEventSink
{
    public const string DirectoryVariable = "HOS_TEST_SERVER_LOG_DIR";

    private static readonly Lock _gate = new();
    private static readonly Lazy<StreamWriter?> _writer = new(Open);
    private static int _hosts;

    private readonly RenderedCompactJsonFormatter _formatter = new();
    private readonly string _host = Interlocked.Increment(ref _hosts).ToString(CultureInfo.InvariantCulture);

    /// <summary>True when the run asked for server logs.</summary>
    public static bool Enabled => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable));

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        if (_writer.Value is not { } writer)
        {
            return;
        }

        using var line = new StringWriter(CultureInfo.InvariantCulture);
        _formatter.Format(logEvent, line);
        var json = line.ToString();
        lock (_gate)
        {
            writer.Write("{\"host\":");
            writer.Write(_host);
            writer.Write(',');
            writer.Write(json.AsSpan(1));
        }
    }

    private static StreamWriter? Open()
    {
        var directory = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        Directory.CreateDirectory(directory);
        var name = Assembly.GetEntryAssembly()?.GetName().Name ?? "tests";
        var stream = new FileStream(Path.Combine(directory, $"{name}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        return new StreamWriter(stream) { AutoFlush = true };
    }
}
