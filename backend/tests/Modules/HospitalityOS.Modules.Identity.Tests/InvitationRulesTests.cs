using System.Collections.Frozen;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Features.Invitations;

namespace HospitalityOS.Modules.Identity.Tests;

/// <summary>
/// The inviter rule (matrix note 1, owner 2026-12-25) on templates that do not exist in the product: every shipped GM
/// holds every sensitive permission it can hand on, so the break attempt needs a GM without one.
/// </summary>
public sealed class InvitationRulesTests
{
    [Fact]
    public void Break_a_gm_without_a_sensitive_permission_cannot_invite_a_role_that_has_it()
    {
        var find = WithoutPermission(SystemRoleTemplates.GeneralManager, Permissions.Guests.ViewSensitive);

        var grantable = InvitationRules.GrantableRoles([SystemRoleTemplates.GeneralManager], find);

        // FDM and REC carry guests.view-sensitive, which this GM lacks; HK carries no sensitive permission.
        Assert.DoesNotContain(SystemRoleTemplates.FrontOfficeManager, grantable);
        Assert.DoesNotContain(SystemRoleTemplates.Receptionist, grantable);
        Assert.Contains(SystemRoleTemplates.Housekeeper, grantable);
    }

    [Fact]
    public void Owner_may_grant_sensitive_permissions_they_do_not_hold_but_never_administrative_ones()
    {
        var owner = SystemRoleTemplates.Find(SystemRoleTemplates.Owner)!;
        Assert.DoesNotContain(Permissions.Guests.ViewSensitive, (IEnumerable<string>)owner.Permissions);

        var grantable = InvitationRules.GrantableRoles([SystemRoleTemplates.Owner], SystemRoleTemplates.Find);
        Assert.Contains(SystemRoleTemplates.GeneralManager, grantable);
        Assert.Contains(SystemRoleTemplates.FrontOfficeManager, grantable);
        Assert.Contains(SystemRoleTemplates.Receptionist, grantable);

        // The exception covers sensitive permissions only: an owner without an administrative one GM holds cannot invite a GM.
        var withoutAdministrative = WithoutPermission(SystemRoleTemplates.Owner, Permissions.Roles.Manage);
        Assert.Equal(PermissionClass.Administrative, PermissionClassification.Of(Permissions.Roles.Manage));
        Assert.DoesNotContain(SystemRoleTemplates.GeneralManager, InvitationRules.GrantableRoles([SystemRoleTemplates.Owner], withoutAdministrative));
    }

    private static Func<string, RoleTemplate?> WithoutPermission(string roleCode, string permission) => code =>
        SystemRoleTemplates.Find(code) is { } template && code == roleCode
            ? template with { Permissions = template.Permissions.Where(held => held != permission).ToFrozenSet(StringComparer.Ordinal) }
            : SystemRoleTemplates.Find(code);
}
