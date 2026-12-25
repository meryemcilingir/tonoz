using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.BuildingBlocks.Realtime;

/// <summary>
/// SignalR group names (realtime.md §3). Built on the server only — from token claims when a connection joins, from the
/// tenant context when a message is sent (T3). Department groups since tasks 2.2/2.4; stay groups (guest hub) since 3.3.
/// </summary>
public static class RealtimeGroups
{
    public static string Property(TenantId tenantId, PropertyId propertyId) => $"t:{tenantId}:p:{propertyId}";

    public static string Board(TenantId tenantId, PropertyId propertyId) => $"{Property(tenantId, propertyId)}:board";

    public static string User(TenantId tenantId, PropertyId propertyId, UserId userId) => $"{Property(tenantId, propertyId)}:u:{userId}";

    /// <summary>Staff of a department (realtime.md §3): who executes or assigns its tasks.</summary>
    public static string Department(TenantId tenantId, PropertyId propertyId, Department department) =>
        $"{Property(tenantId, propertyId)}:d:{department.ToString().ToLowerInvariant()}";

    /// <summary>The guest connections of one stay (task 3.3, guest hub): joined from the guest JWT's stay claim only.</summary>
    public static string Stay(TenantId tenantId, PropertyId propertyId, Guid stayId) => $"{Property(tenantId, propertyId)}:s:{stayId}";
}

/// <summary>Departments with a realtime group (tasks 2.2, 2.4, 3.3).</summary>
public enum Department
{
    /// <summary>Holders of <c>hk.tasks.execute</c> or <c>hk.tasks.assign</c>.</summary>
    Housekeeping,

    /// <summary>Holders of <c>workorders.execute</c> or <c>workorders.assign</c>.</summary>
    Maintenance,

    /// <summary>Holders of <c>requests.manage</c>: the guest requests queue (task 3.3).</summary>
    GuestServices,

    /// <summary>Holders of <c>orders.view</c>: the kitchen display, the runner list and the F&amp;B manager (task 3.4).</summary>
    Dining,
}
