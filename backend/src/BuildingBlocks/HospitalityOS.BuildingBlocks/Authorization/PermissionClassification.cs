using System.Collections.Frozen;

namespace HospitalityOS.BuildingBlocks.Authorization;

/// <summary>How much power a permission carries (owner, 2026-12-24, task 3.8).</summary>
public enum PermissionClass
{
    /// <summary>Administers people, setup, rules or the platform: an inviter never grants one they do not hold.</summary>
    Administrative,

    /// <summary>Reaches personal or financial data beyond the daily work (ID documents, export, erasure, limits).</summary>
    Sensitive,

    /// <summary>The daily work of a department (check in, clean, repair, serve).</summary>
    Operational,
}

/// <summary>
/// The one place that classifies every permission of <see cref="Permissions"/>. A new permission fails
/// <c>PermissionClassificationTests</c> until it is added here. Invitations (ADR-0024) compare the
/// <see cref="PermissionClass.Administrative"/> class strictly; sensitive and operational permissions come with the role
/// mapping (the role templates are not nested: OW does not hold <c>guests.view-sensitive</c>, GM does not execute
/// housekeeping tasks).
/// </summary>
public static class PermissionClassification
{
    private static readonly FrozenDictionary<string, PermissionClass> _classes = new Dictionary<string, PermissionClass>(StringComparer.Ordinal)
    {
        [Permissions.Platform.TenantsManage] = PermissionClass.Administrative,
        [Permissions.Platform.Impersonate] = PermissionClass.Administrative,
        [Permissions.Platform.OutboxManage] = PermissionClass.Administrative,
        [Permissions.Organization.PropertiesManage] = PermissionClass.Administrative,
        [Permissions.Staff.Invite] = PermissionClass.Administrative,
        [Permissions.Staff.Manage] = PermissionClass.Administrative,
        [Permissions.Roles.Manage] = PermissionClass.Administrative,
        [Permissions.PropertySetup.Manage] = PermissionClass.Administrative,
        [Permissions.Rates.Manage] = PermissionClass.Administrative,
        [Permissions.Sla.PoliciesManage] = PermissionClass.Administrative,
        [Permissions.Concierge.Configure] = PermissionClass.Administrative,
        [Permissions.Automations.Manage] = PermissionClass.Administrative,
        [Permissions.Audit.View] = PermissionClass.Administrative,

        [Permissions.Guests.ViewSensitive] = PermissionClass.Sensitive,
        [Permissions.Guests.Export] = PermissionClass.Sensitive,
        [Permissions.Guests.Erase] = PermissionClass.Sensitive,
        [Permissions.Folio.ReverseAboveLimit] = PermissionClass.Sensitive,
        [Permissions.Reports.Financial] = PermissionClass.Sensitive,
        [Permissions.Concierge.LogsView] = PermissionClass.Sensitive,

        // Owner, 2026-12-26: creates refunds (the room charge is reversed), so not an execution permission.
        [Permissions.Orders.CancelDelivered] = PermissionClass.Sensitive,

        // Owner, 2026-12-26: erases evidence that may show guests (GDPR), audited with a reason.
        [Permissions.WorkOrders.DeletePhotos] = PermissionClass.Sensitive,

        [Permissions.Reservations.View] = PermissionClass.Operational,
        [Permissions.Reservations.Create] = PermissionClass.Operational,
        [Permissions.Reservations.Modify] = PermissionClass.Operational,
        [Permissions.Reservations.Cancel] = PermissionClass.Operational,
        [Permissions.Reservations.AssignRoom] = PermissionClass.Operational,
        [Permissions.Inventory.Overbook] = PermissionClass.Operational,
        [Permissions.Stays.CheckIn] = PermissionClass.Operational,
        [Permissions.Stays.CheckOut] = PermissionClass.Operational,
        [Permissions.Stays.Move] = PermissionClass.Operational,
        [Permissions.Stays.Extend] = PermissionClass.Operational,
        [Permissions.NightAudit.Run] = PermissionClass.Operational,
        [Permissions.Folio.View] = PermissionClass.Operational,
        [Permissions.Folio.PostCharge] = PermissionClass.Operational,
        [Permissions.Folio.Reverse] = PermissionClass.Operational,
        [Permissions.Payments.Record] = PermissionClass.Operational,
        [Permissions.Guests.View] = PermissionClass.Operational,
        [Permissions.Housekeeping.BoardView] = PermissionClass.Operational,
        [Permissions.Housekeeping.TasksAssign] = PermissionClass.Operational,
        [Permissions.Housekeeping.TasksInspect] = PermissionClass.Operational,
        [Permissions.Housekeeping.TasksExecute] = PermissionClass.Operational,
        [Permissions.WorkOrders.Create] = PermissionClass.Operational,
        [Permissions.WorkOrders.Assign] = PermissionClass.Operational,
        [Permissions.WorkOrders.Execute] = PermissionClass.Operational,
        [Permissions.Rooms.SetOutOfOrder] = PermissionClass.Operational,
        [Permissions.Requests.Create] = PermissionClass.Operational,
        [Permissions.Requests.Manage] = PermissionClass.Operational,
        [Permissions.Sla.View] = PermissionClass.Operational,
        [Permissions.Recovery.CasesManage] = PermissionClass.Operational,
        [Permissions.Recovery.Compensate] = PermissionClass.Sensitive,
        [Permissions.Recovery.ApproveCompensation] = PermissionClass.Sensitive,
        [Permissions.Menu.Manage] = PermissionClass.Operational,
        [Permissions.Stock.Manage] = PermissionClass.Operational,
        [Permissions.Orders.View] = PermissionClass.Operational,
        [Permissions.Orders.Deliver] = PermissionClass.Operational,
        [Permissions.Orders.Prepare] = PermissionClass.Operational,
        [Permissions.Automations.DryRun] = PermissionClass.Operational,
        [Permissions.Timeline.View] = PermissionClass.Operational,
        [Permissions.Reports.Operational] = PermissionClass.Operational,
        [Permissions.Handover.Write] = PermissionClass.Operational,
        [Permissions.Handover.View] = PermissionClass.Operational,
        [Permissions.Handover.Approve] = PermissionClass.Operational,
        [Permissions.Notifications.View] = PermissionClass.Operational,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every classified permission and its class.</summary>
    public static IReadOnlyDictionary<string, PermissionClass> All => _classes;

    /// <summary>The class of <paramref name="permission"/>; an unknown permission is treated as administrative (fail closed).</summary>
    public static PermissionClass Of(string permission) =>
        _classes.TryGetValue(permission, out var permissionClass) ? permissionClass : PermissionClass.Administrative;
}
