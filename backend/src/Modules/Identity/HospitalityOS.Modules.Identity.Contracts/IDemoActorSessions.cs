using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Identity.Contracts;

/// <summary>
/// Sign-ins for the Hotel Day Simulator's actors (task 3.11, ADR-0032): the demo tenant's seeded user with a role, through
/// the real session and token path — like the demo role switch, but for the simulator instead of a visitor. The
/// simulator then calls the real endpoints with the token, so permissions, validation and idempotency apply as for a
/// person (modules.md §2: an orchestrator never does what a user could not).
/// </summary>
public interface IDemoActorSessions
{
    /// <summary>
    /// A session for the user holding <paramref name="roleCode"/> at a property of <paramref name="demoTenant"/>;
    /// <see langword="null"/> unless the tenant is the hotel or sibling of a live sandbox (rule T6) and has such a user.
    /// </summary>
    Task<DemoActorSession?> StartAsync(TenantId demoTenant, string roleCode, CancellationToken cancellationToken);
}

/// <summary>An actor's access token, when it expires (platform time), the user and their property.</summary>
public sealed record DemoActorSession(string AccessToken, DateTimeOffset ExpiresAt, Guid UserId, PropertyId PropertyId);
