using System.Text.RegularExpressions;

namespace HospitalityOS.ArchitectureTests;

/// <summary>
/// Tests never read the machine's date (owner, 2026-12-24, after the second date-dependent failure): backend tests use
/// the run's <c>TestClock</c> (a fixed start that runs at real speed) and <c>@now</c> in SQL; timeouts use a
/// <c>Stopwatch</c>. E2E tests take "today" from the API's business date, never from <c>new Date()</c>. A test whose result
/// depended on the day would pass on one date and fail on the next; the "Backend on awkward dates" workflow runs the suite
/// with the system date moved to prove it.
/// </summary>
public sealed partial class TestClockGuardTests
{
    /// <summary>Files allowed to name the machine's clock: the tests of <c>SystemClock</c>, the run clock and its SQL binding.</summary>
    private static readonly string[] _allowed =
    [
        "HospitalityOS.BuildingBlocks.Tests/Time/ClockTests.cs",
        "HospitalityOS.Testing/Time/TestClock.cs",
        "HospitalityOS.IntegrationTests.Shared/RunClockSql.cs",
        "HospitalityOS.ArchitectureTests/TestClockGuardTests.cs",
    ];

    [Fact]
    public void Backend_tests_read_the_run_clock_never_the_machines()
    {
        var tests = Path.Combine(ProductionComposeTests.ComposeFile.RepositoryRoot(), "backend", "tests");
        var offenders = SourceFiles(tests, "*.cs")
            .Where(file => !_allowed.Any(allowed => Relative(tests, file).Equals(allowed, StringComparison.Ordinal)))
            .SelectMany(file => Matches(tests, file, RealClock()))
            .ToList();

        Assert.True(offenders.Count == 0, "Use TestClock.Now (C#), @now (SQL) or a Stopwatch (timeouts) instead of:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void E2e_tests_take_today_from_the_business_date()
    {
        var apps = Path.Combine(ProductionComposeTests.ComposeFile.RepositoryRoot(), "frontend", "apps");
        var offenders = Directory.EnumerateDirectories(apps, "*-e2e")
            .SelectMany(app => SourceFiles(app, "*.ts"))
            .SelectMany(file => Matches(apps, file, BrowserToday()))
            .ToList();

        Assert.True(offenders.Count == 0, "Read the business date from the API (businessDate) instead of:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void The_guard_finds_what_it_forbids()
    {
        // The patterns themselves, so a typo cannot turn the guard into a test that always passes.
        Assert.Matches(RealClock(), "var at = DateTimeOffset.UtcNow;");
        Assert.Matches(RealClock(), "if (DateTime.Now > x)");
        Assert.Matches(RealClock(), "new VirtualClock(TimeProvider.System)");
        Assert.Matches(RealClock(), "VALUES (@id, now())");
        Assert.Matches(RealClock(), "WHERE business_date = CURRENT_DATE");
        Assert.DoesNotMatch(RealClock(), "VALUES (@id, @now)");
        Assert.DoesNotMatch(RealClock(), "TestClock.Now");
        Assert.Matches(BrowserToday(), "const today = new Date();");
        Assert.DoesNotMatch(BrowserToday(), "new Date(`${iso}T00:00:00Z`)");
    }

    private static IEnumerable<string> SourceFiles(string root, string pattern) =>
        Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj" or "node_modules"));

    private static IEnumerable<string> Matches(string root, string file, Regex pattern) =>
        File.ReadLines(file)
            .Select((line, index) => (Line: line, Number: index + 1))
            .Where(candidate => pattern.IsMatch(candidate.Line))
            .Select(candidate => $"{Relative(root, file)}:{candidate.Number}: {candidate.Line.Trim()}");

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    [GeneratedRegex(@"\bDateTime\.(Now|UtcNow|Today)\b|\bDateTimeOffset\.(Now|UtcNow)\b|\bTimeProvider\.System\b|\bnow\(\)|\b(current_date|current_timestamp|localtimestamp|clock_timestamp|transaction_timestamp|statement_timestamp)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RealClock();

    [GeneratedRegex(@"new Date\(\s*\)")]
    private static partial Regex BrowserToday();
}
