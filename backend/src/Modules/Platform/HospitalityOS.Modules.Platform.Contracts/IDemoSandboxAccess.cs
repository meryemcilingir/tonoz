using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Platform.Contracts;

/// <summary>
/// The visitor's access to a demo sandbox (ADR-0007, rule T6): the sandbox id and the demo token answered when it was
/// created. Used by the demo role switch to learn which demo tenants the token opens.
/// </summary>
public interface IDemoSandboxAccess
{
    /// <summary>Demo mode (<c>Demo:Enabled</c>): without it, no demo endpoint is mapped.</summary>
    bool Enabled { get; }

    /// <summary>
    /// The sandbox's tenants when <paramref name="token"/> belongs to the sandbox, it has not expired and both tenants
    /// are demo tenants; otherwise <see langword="null"/> (the caller answers 404 and reveals nothing).
    /// </summary>
    Task<DemoSandboxGrant?> VerifyAsync(Guid sandboxId, string? token, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="tenantId"/> is the hotel or the sibling of a sandbox that has not expired, and a demo tenant
    /// (task 3.11, rule T6): the Hotel Day Simulator acts only in such a tenant — never in a template, never in a hotel's.
    /// </summary>
    Task<bool> IsLiveDemoTenantAsync(TenantId tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// The stay pinned for the demo's guest role in a sandbox tenant (ADR-0032 §4, <c>platform.demo_guest_stays</c>), or
    /// <see langword="null"/> when none is pinned. Stored in the database, so a restart never pins another stay.
    /// </summary>
    Task<Guid?> DemoGuestStayAsync(TenantId tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Pins <paramref name="stayId"/> for the demo's guest role when no stay is pinned (<paramref name="replacing"/> null)
    /// or when the pinned one is <paramref name="replacing"/> (it left the house); otherwise the pin stays as it is — two
    /// callers at once end with one pin. Only in a live sandbox's tenant (T6). Answers the stay pinned afterwards.
    /// </summary>
    Task<Guid?> PinDemoGuestStayAsync(TenantId tenantId, Guid? replacing, Guid stayId, CancellationToken cancellationToken);
}

/// <summary>An open sandbox: the template hotel's tenant, its sibling (Harbor City Hotel) and the expiry.</summary>
public sealed record DemoSandboxGrant(Guid SandboxId, TenantId Hotel, TenantId Sibling, DateTimeOffset ExpiresAt);
