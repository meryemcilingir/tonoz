using HospitalityOS.BuildingBlocks.Security;

namespace HospitalityOS.Modules.Identity.Contracts;

/// <summary>A staff member as other modules may show them: id and display name only (no e-mail, no roles).</summary>
public sealed record StaffMember(UserId Id, string DisplayName);

/// <summary>
/// Synchronous queries of who may do what in the <b>current</b> tenant and property (modules.md §3: Housekeeping,
/// Maintenance and Notifications → Identity). Runs in the caller's unit of work and tenant context (T1, T2): a user of
/// another tenant, or one whose roles do not cover the current property, never qualifies. Requires a property context.
/// </summary>
public interface IIdentityApi
{
    /// <summary>
    /// True when <paramref name="userId"/> is an active user with an active membership in the current tenant and a role
    /// covering the current (active) property that grants <paramref name="permission"/>. Server-side check of a user id
    /// that came from a client, e.g. the assignee of a task (security-and-authorization.md: never trust client ids).
    /// </summary>
    Task<bool> HasPermissionAsync(UserId userId, string permission, CancellationToken cancellationToken);

    /// <summary>Every user for whom <see cref="HasPermissionAsync"/> is true, ordered by display name.</summary>
    Task<IReadOnlyList<StaffMember>> ListWithPermissionAsync(string permission, CancellationToken cancellationToken);

    /// <summary>
    /// The role codes of <paramref name="userId"/> that cover the current (active) property, with the same rules as
    /// <see cref="HasPermissionAsync"/> (Guests: which department's view of a guest the caller gets, task 3.7).
    /// </summary>
    Task<IReadOnlyList<string>> RoleCodesAsync(UserId userId, CancellationToken cancellationToken);
}
