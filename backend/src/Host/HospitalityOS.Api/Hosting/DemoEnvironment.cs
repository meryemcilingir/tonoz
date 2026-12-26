namespace HospitalityOS.Api.Hosting;

/// <summary>
/// The three ways the API runs (deployment.md): <c>Production</c> (a hotel's data; demo features off),
/// <c>Demo</c> (the hosted showcase: public sandboxes and the demo role switch, within the ADR-0006 limits) and
/// <c>Development</c>/<c>Testing</c>. A separate environment rather than a flag: its settings are a file of their own in
/// the image (<c>appsettings.Demo.json</c>), the UI can say "demo" without guessing, and the checks below need nothing
/// but the environment name. Verified before the services are built, so a wrong combination never starts:
/// <list type="bullet">
/// <item>Demo features (<c>Demo:Enabled</c>) exist only in Development, Testing and Demo — never in Production.</item>
/// <item>Demo always has them on, with the limits: sandboxes live at most 3 h, at most 50 at a time, at most 3 new ones
/// per client IP and hour (rate limiting on).</item>
/// <item>Demo always runs the simulated AI provider (A6, ADR-0030).</item>
/// <item>The virtual clock (<c>seed-demo</c>) is refused outside Development by <c>SeedDemoMode</c>, Demo included.</item>
/// </list>
/// </summary>
internal static class DemoEnvironment
{
    public const string Name = "Demo";

    public static readonly TimeSpan MaxSandboxLifetime = TimeSpan.FromHours(3);
    public const int MaxActiveSandboxes = 50;
    public const int MaxSandboxesPerIpAndHour = 3;

    private static readonly string[] _environmentsWithDemoFeatures = ["Development", "Testing", Name];

    public static bool IsDemo(IHostEnvironment environment) => environment.IsEnvironment(Name);

    /// <summary>Throws — the application does not start — when the environment and the demo settings do not fit.</summary>
    public static void Verify(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var configuration = builder.Configuration;
        var environment = builder.Environment.EnvironmentName;
        var demoEnabled = configuration.GetValue<bool>("Demo:Enabled");

        if (demoEnabled && !_environmentsWithDemoFeatures.Contains(environment, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Demo features (Demo:Enabled) run only in the Development, Testing and Demo environments; this is '{environment}'. The application does not start.");
        }

        if (!IsDemo(builder.Environment))
        {
            return;
        }

        var problems = new List<string>();
        if (!demoEnabled)
        {
            problems.Add("Demo:Enabled must be true");
        }

        var lifetime = configuration.GetValue("Demo:SandboxLifetime", MaxSandboxLifetime);
        if (lifetime <= TimeSpan.Zero || lifetime > MaxSandboxLifetime)
        {
            problems.Add($"Demo:SandboxLifetime must be at most {MaxSandboxLifetime} (is {lifetime})");
        }

        var active = configuration.GetValue("Demo:MaxActiveSandboxes", MaxActiveSandboxes);
        if (active is < 1 or > MaxActiveSandboxes)
        {
            problems.Add($"Demo:MaxActiveSandboxes must be 1..{MaxActiveSandboxes} (is {active})");
        }

        if (!configuration.GetValue("RateLimiting:Enabled", true))
        {
            problems.Add("RateLimiting:Enabled must be true");
        }

        // A6 (ADR-0030): the public demo always uses the simulated AI provider — no key, no external call, no cost.
        if (!string.Equals(configuration["Ai:Provider"] ?? "Simulated", "Simulated", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Ai:Provider must be Simulated");
        }

        var perIp = configuration.GetValue("RateLimiting:DemoSandboxesPerHour", MaxSandboxesPerIpAndHour);
        if (perIp is < 1 or > MaxSandboxesPerIpAndHour)
        {
            problems.Add($"RateLimiting:DemoSandboxesPerHour must be 1..{MaxSandboxesPerIpAndHour} (is {perIp})");
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The Demo environment runs only with the sandbox limits (ADR-0006): {string.Join("; ", problems)}. The application does not start.");
        }
    }
}
