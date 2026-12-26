using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Simulation.DaySimulator;
using HospitalityOS.Testing.Time;

namespace HospitalityOS.Simulation.Tests;

/// <summary>
/// The per-tenant virtual clocks of the Hotel Day Simulator (task 3.11, ADR-0032), on a fake platform clock: each demo
/// tenant runs at its own speed and no change to one ever moves another; time never runs backwards nor behind platform
/// time; a tenant without a timeline — any non-demo tenant — reads platform time, also through the application's clock.
/// </summary>
public sealed class DemoClocksTests
{
    private static readonly DateTimeOffset _start = new(2030, 6, 12, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Two_demo_tenants_at_different_speeds_never_affect_each_others_clocks()
    {
        var platform = new FakeClock(_start);
        var clocks = new DemoClocks(platform);
        var (fast, slow, other) = (Tenant(), Tenant(), Tenant());

        clocks.SetSpeed(fast, 60);
        clocks.SetSpeed(slow, 10);
        platform.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(_start.AddMinutes(60), clocks.NowOf(fast));
        Assert.Equal(_start.AddMinutes(10), clocks.NowOf(slow));
        Assert.Equal(_start.AddMinutes(1), clocks.NowOf(other)); // no timeline: platform time

        // Pausing, jumping and speeding up the fast one leaves the slow one exactly where its own speed takes it.
        clocks.SetSpeed(fast, 0);
        clocks.AdvanceTo(fast, _start.AddHours(3));
        platform.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(_start.AddHours(3), clocks.NowOf(fast));
        Assert.Equal(_start.AddMinutes(20), clocks.NowOf(slow));
        clocks.SetSpeed(fast, 10);
        platform.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(_start.AddHours(3).AddMinutes(10), clocks.NowOf(fast));
        Assert.Equal(_start.AddMinutes(30), clocks.NowOf(slow));
        Assert.Equal(10, clocks.SpeedOf(slow));

        // Forgetting one tenant (its sandbox is gone) touches nobody else.
        clocks.Forget(fast);
        Assert.Equal(_start.AddMinutes(3), clocks.NowOf(fast));
        Assert.Equal(_start.AddMinutes(30), clocks.NowOf(slow));
    }

    [Fact]
    public void A_tenants_clock_never_runs_backwards_nor_behind_platform_time()
    {
        var platform = new FakeClock(_start);
        var clocks = new DemoClocks(platform);
        var tenant = Tenant();

        clocks.AdvanceTo(tenant, _start.AddHours(2));
        clocks.AdvanceTo(tenant, _start.AddHours(1)); // earlier: ignored
        Assert.Equal(_start.AddHours(2), clocks.NowOf(tenant));

        var seen = clocks.NowOf(tenant);
        foreach (var speed in new[] { 60, 0, 1, 10, 0, 60 })
        {
            clocks.SetSpeed(tenant, speed);
            platform.Advance(TimeSpan.FromSeconds(30));
            var now = clocks.NowOf(tenant);
            Assert.True(now >= seen, $"{now:O} < {seen:O} at speed {speed}");
            Assert.True(now >= platform.UtcNow);
            seen = now;
        }

        // Paused long enough, platform time overtakes it: it then simply follows platform time.
        clocks.SetSpeed(tenant, 0);
        platform.Advance(TimeSpan.FromDays(1));
        Assert.Equal(platform.UtcNow, clocks.NowOf(tenant));
    }

    [Fact]
    public void The_application_clock_shifts_only_inside_a_simulated_tenants_flow()
    {
        var platform = new FakeClock(_start);
        var clocks = new DemoClocks(platform);
        var clock = new TenantAwareClock(platform, clocks);
        var (simulated, hotel) = (Tenant(), Tenant());
        clocks.AdvanceTo(simulated, _start.AddHours(4));

        Assert.Equal(_start, clock.UtcNow); // no tenant flow
        Assert.Equal(_start, new PlatformClock(clock).UtcNow);
        RunAs(hotel, () => Assert.Equal(_start, clock.UtcNow));
        RunAs(simulated, () =>
        {
            Assert.Equal(_start.AddHours(4), clock.UtcNow);
            Assert.Equal(_start, new PlatformClock(clock).UtcNow); // tokens, signed links, outbox due times
        });
        Assert.Equal(_start, clock.UtcNow); // the flow's tenant ended with it
    }

    private static TenantId Tenant() => new(Guid.CreateVersion7());

    private static void RunAs(TenantId tenant, Action check)
    {
        // A tenant flow as the middleware and the consumers run it: the context set inside an asynchronous method.
        Task.Run(async () =>
        {
            new TenantContext().Set(tenant, null);
            await Task.Yield();
            check();
        }).GetAwaiter().GetResult();
    }
}
