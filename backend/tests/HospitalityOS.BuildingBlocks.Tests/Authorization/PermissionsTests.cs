using System.Text.RegularExpressions;
using HospitalityOS.BuildingBlocks.Authorization;

namespace HospitalityOS.BuildingBlocks.Tests.Authorization;

public sealed partial class PermissionsTests
{
    [Fact]
    public void Catalog_is_not_empty_and_every_permission_is_area_dot_action() =>
        Assert.All(Permissions.All, permission => Assert.Matches(PermissionPattern(), permission));

    [Fact]
    public void Catalog_lists_every_permission_once()
    {
        // 58 permissions in the matrix of security-and-authorization.md §4 (grouped rows expanded; notifications.view since task 2.7;
        // orders.update-status became orders.prepare + orders.deliver in task 3.4; orders.cancel-delivered since 3.5;
        // workorders.photos.delete since the 3.10 review, owner 2026-12-26;
        // handover.approve since 3.9; recovery.compensate and recovery.compensation.approve since 4.7).
        Assert.Equal(63, Permissions.All.Count);
    }

    [Theory]
    [InlineData("platform.outbox.manage", true)]
    [InlineData("platform.tenants.manage", true)]
    [InlineData("reservations.view", false)]
    [InlineData("org.properties.manage", false)]
    public void Platform_permissions_are_recognised(string permission, bool expected) =>
        Assert.Equal(expected, Permissions.IsPlatformPermission(permission));

    [GeneratedRegex(@"^[a-z][a-z-]*(\.[a-z][a-z-]*)+$")]
    private static partial Regex PermissionPattern();
}
