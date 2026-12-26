using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.BuildingBlocks.Time;

/// <summary>
/// Per-tenant time shifts (task 3.11, ADR-0032): the Hotel Day Simulator's virtual clock of a demo tenant. Implemented by
/// the simulator and registered only where demo sandboxes exist — never in Production (<c>DemoEnvironment</c>).
/// </summary>
public interface ITenantTimeShifts
{
    /// <summary>The tenant's virtual "now" for the platform instant <paramref name="platformNow"/>; <see langword="false"/> when the tenant runs on platform time.</summary>
    bool TryGetNow(TenantId tenantId, DateTimeOffset platformNow, out DateTimeOffset now);
}

/// <summary>
/// The application's <see cref="IClock"/> where demo sandboxes exist (ADR-0032): inside a tenant flow
/// (<see cref="AmbientTenant"/>) whose tenant the simulator drives, the tenant's virtual time; everywhere else the
/// platform clock. Security and delivery timestamps that are checked outside the tenant's flow — access tokens, signed
/// file links, outbox due times — use <see cref="PlatformClock"/> instead.
/// </summary>
public sealed class TenantAwareClock(IClock platform, ITenantTimeShifts shifts) : IClock
{
    /// <summary>The clock underneath (system time in an application, the test's clock in tests).</summary>
    public IClock Platform { get; } = platform ?? throw new ArgumentNullException(nameof(platform));

    public DateTimeOffset UtcNow
    {
        get
        {
            var now = Platform.UtcNow;
            return AmbientTenant.Current is { } tenant && shifts.TryGetNow(tenant, now, out var shifted) ? shifted : now;
        }
    }
}

/// <summary>
/// Platform time, never shifted by a tenant (ADR-0032): for instants another flow checks without the tenant's context —
/// token lifetimes, signed link expiry, outbox due times. Without a simulator it is the same as <see cref="IClock"/>.
/// </summary>
public sealed class PlatformClock : IClock
{
    private readonly IClock _inner;

    public PlatformClock(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _inner = clock is TenantAwareClock shifted ? shifted.Platform : clock;
    }

    public DateTimeOffset UtcNow => _inner.UtcNow;
}
