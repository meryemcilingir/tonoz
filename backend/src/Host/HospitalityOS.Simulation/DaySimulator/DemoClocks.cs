using System.Collections.Concurrent;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// One demo tenant's virtual clock (ADR-0032): from the platform instant <see cref="AnchorPlatform"/> it runs at
/// <see cref="Speed"/> times real speed from <see cref="AnchorVirtual"/>. Speed 0 is paused.
/// </summary>
public sealed record TenantTimeline(DateTimeOffset AnchorPlatform, DateTimeOffset AnchorVirtual, int Speed)
{
    public DateTimeOffset At(DateTimeOffset platformNow) =>
        AnchorVirtual + TimeSpan.FromTicks((platformNow - AnchorPlatform).Ticks * Speed);
}

/// <summary>
/// The virtual clocks of the demo tenants the Hotel Day Simulator drives (task 3.11, ADR-0032) — one per tenant, kept in
/// memory (single instance, ADR-0010; a sandbox lives three hours). A tenant without an entry runs on platform time; an
/// entry exists only for a tenant the simulator verified as a live sandbox tenant (<see cref="ScenarioRuns"/>), and this
/// type is registered only where demo sandboxes exist — never in Production.
/// </summary>
/// <remarks>
/// A tenant's virtual time never moves backwards and never falls behind platform time: speeding up, pausing, resuming and
/// jumping all re-anchor at the current virtual instant, and a jump to an earlier instant is ignored. Tenants never share
/// a timeline: every change replaces exactly one tenant's entry.
/// </remarks>
public sealed class DemoClocks : ITenantTimeShifts
{
    /// <summary>The speeds a visitor can choose (1 simulated hour per real minute at most, demo-and-simulation.md §6).</summary>
    public static readonly IReadOnlyList<int> Speeds = [1, 10, 60];

    private readonly Lazy<IClock> _platformClock;
    private readonly ConcurrentDictionary<TenantId, TenantTimeline> _timelines = new();

    /// <summary>On <paramref name="platform"/> (tests).</summary>
    public DemoClocks(IClock platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        _platformClock = new Lazy<IClock>(() => new PlatformClock(platform));
    }

    /// <summary>On the host's <see cref="PlatformClock"/>, resolved on first use: the host's clock itself reads these timelines.</summary>
    public DemoClocks(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _platformClock = new Lazy<IClock>(() => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<PlatformClock>(services));
    }

    public DateTimeOffset PlatformNow => Platform.UtcNow;

    private IClock Platform => _platformClock.Value;

    public bool TryGetNow(TenantId tenantId, DateTimeOffset platformNow, out DateTimeOffset now)
    {
        if (_timelines.TryGetValue(tenantId, out var timeline))
        {
            var virtualNow = timeline.At(platformNow);
            now = virtualNow > platformNow ? virtualNow : platformNow;
            return true;
        }

        now = platformNow;
        return false;
    }

    /// <summary>The tenant's current instant (platform time when it has no timeline).</summary>
    public DateTimeOffset NowOf(TenantId tenantId)
    {
        var platformNow = Platform.UtcNow;
        return TryGetNow(tenantId, platformNow, out var now) ? now : platformNow;
    }

    /// <summary>The tenant's speed: 0 paused, 1 when it has no timeline.</summary>
    public int SpeedOf(TenantId tenantId) => _timelines.TryGetValue(tenantId, out var timeline) ? timeline.Speed : 1;

    /// <summary>Runs the tenant's clock at <paramref name="speed"/> (0 = paused) from its current instant.</summary>
    public void SetSpeed(TenantId tenantId, int speed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        _timelines.AddOrUpdate(
            tenantId,
            _ => new TenantTimeline(Platform.UtcNow, Platform.UtcNow, speed),
            (_, current) => Reanchor(current, speed));
    }

    /// <summary>Moves the tenant's clock forward to <paramref name="instant"/> and keeps its speed; an earlier instant is ignored.</summary>
    public void AdvanceTo(TenantId tenantId, DateTimeOffset instant) =>
        _timelines.AddOrUpdate(
            tenantId,
            _ => new TenantTimeline(Platform.UtcNow, Max(instant, Platform.UtcNow), 1),
            (_, current) =>
            {
                var platformNow = Platform.UtcNow;
                var now = Max(current.At(platformNow), platformNow);
                return new TenantTimeline(platformNow, Max(instant, now), current.Speed);
            });

    /// <summary>Forgets the tenant (its sandbox is gone): nothing else changes.</summary>
    public void Forget(TenantId tenantId) => _timelines.TryRemove(tenantId, out _);

    private TenantTimeline Reanchor(TenantTimeline current, int speed)
    {
        var platformNow = Platform.UtcNow;
        return new TenantTimeline(platformNow, Max(current.At(platformNow), platformNow), speed);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
