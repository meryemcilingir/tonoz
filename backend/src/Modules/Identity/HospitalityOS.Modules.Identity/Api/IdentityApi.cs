using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Identity.Domain.Memberships;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Domain.Users;
using HospitalityOS.Modules.Identity.Infrastructure;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Identity.Api;

/// <summary>
/// <see cref="IIdentityApi"/> over Identity's own tables, with the same rules as the caller's effective permissions
/// (GetEffectivePermissions): active user, active membership in the tenant, an assignment covering the property whose
/// role template grants the permission; nothing for a property that is not an active property of the tenant.
/// </summary>
internal sealed class IdentityApi(IdentityDbContext db, ITenantContext tenant, IPropertyRegistry properties) : IIdentityApi
{
    public async Task<bool> HasPermissionAsync(UserId userId, string permission, CancellationToken cancellationToken) =>
        (await HoldersAsync(permission, userId, cancellationToken)).Count > 0;

    public Task<IReadOnlyList<StaffMember>> ListWithPermissionAsync(string permission, CancellationToken cancellationToken) =>
        HoldersAsync(permission, only: null, cancellationToken);

    public async Task<IReadOnlyList<string>> RoleCodesAsync(UserId userId, CancellationToken cancellationToken)
    {
        var tenantId = tenant.RequireTenantId();
        if (tenant.PropertyId is not { } propertyId || !await properties.IsActivePropertyAsync(propertyId, cancellationToken))
        {
            return [];
        }

        var property = propertyId.Value;
        return await (
                from assignment in db.RoleAssignments
                join membership in db.Memberships on new { assignment.TenantId, assignment.UserId } equals new { membership.TenantId, membership.UserId }
                join user in db.Users on assignment.UserId equals user.Id
                where assignment.TenantId == tenantId
                    && assignment.UserId == userId
                    && (assignment.ScopeType == RoleScopeType.Organization || assignment.ScopeId == property)
                    && membership.Status == MembershipStatus.Active
                    && user.Status == UserStatus.Active
                select assignment.RoleCode)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<StaffMember>> HoldersAsync(string permission, UserId? only, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        var tenantId = tenant.RequireTenantId();
        if (tenant.PropertyId is not { } propertyId || !await properties.IsActivePropertyAsync(propertyId, cancellationToken))
        {
            return [];
        }

        var roles = SystemRoleTemplates.All.Where(role => role.Permissions.Contains(permission)).Select(role => role.Code).ToList();
        if (roles.Count == 0)
        {
            return [];
        }

        var property = propertyId.Value;
        var holders = await (
                from assignment in db.RoleAssignments
                join membership in db.Memberships on new { assignment.TenantId, assignment.UserId } equals new { membership.TenantId, membership.UserId }
                join user in db.Users on assignment.UserId equals user.Id
                where assignment.TenantId == tenantId
                    && roles.Contains(assignment.RoleCode)
                    && (assignment.ScopeType == RoleScopeType.Organization || assignment.ScopeId == property)
                    && membership.Status == MembershipStatus.Active
                    && user.Status == UserStatus.Active
                    && (only == null || assignment.UserId == only)
                select new { user.Id, user.DisplayName })
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. holders.OrderBy(holder => holder.DisplayName, StringComparer.CurrentCulture).Select(holder => new StaffMember(holder.Id, holder.DisplayName))];
    }
}
