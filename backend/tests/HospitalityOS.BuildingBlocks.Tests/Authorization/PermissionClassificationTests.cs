using System.Reflection;
using HospitalityOS.BuildingBlocks.Authorization;

namespace HospitalityOS.BuildingBlocks.Tests.Authorization;

/// <summary>
/// Every permission is classified exactly once (owner, 2026-12-24): a new permission in <see cref="Permissions"/> fails
/// here until <see cref="PermissionClassification"/> says whether it is administrative, sensitive or operational — like
/// the check that every endpoint declares a permission.
/// </summary>
public sealed class PermissionClassificationTests
{
    [Fact]
    public void Every_permission_is_classified_and_nothing_else_is()
    {
        var declared = DeclaredPermissions();

        Assert.Empty(declared.Except(PermissionClassification.All.Keys, StringComparer.Ordinal));
        Assert.Empty(PermissionClassification.All.Keys.Except(declared, StringComparer.Ordinal));
    }

    [Fact]
    public void Granting_and_setup_permissions_are_administrative_and_an_unknown_one_fails_closed()
    {
        Assert.Equal(PermissionClass.Administrative, PermissionClassification.Of(Permissions.Staff.Invite));
        Assert.Equal(PermissionClass.Administrative, PermissionClassification.Of(Permissions.Roles.Manage));
        Assert.Equal(PermissionClass.Sensitive, PermissionClassification.Of(Permissions.Guests.ViewSensitive));
        Assert.Equal(PermissionClass.Operational, PermissionClassification.Of(Permissions.Stays.CheckIn));
        Assert.Equal(PermissionClass.Operational, PermissionClassification.Of(Permissions.Orders.Deliver));
        Assert.Equal(PermissionClass.Administrative, PermissionClassification.Of("something.new"));
    }

    [Fact]
    public void Refunds_and_erasing_photos_are_sensitive_not_execution_permissions()
    {
        // Owner, 2026-12-26: cancelling a delivered order creates a refund; deleting a photo erases evidence (GDPR).
        Assert.Equal(PermissionClass.Sensitive, PermissionClassification.Of(Permissions.Orders.CancelDelivered));
        Assert.Equal(PermissionClass.Sensitive, PermissionClassification.Of(Permissions.WorkOrders.DeletePhotos));
    }

    private static List<string> DeclaredPermissions() =>
        [.. typeof(Permissions).GetNestedTypes(BindingFlags.Public)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)];
}
