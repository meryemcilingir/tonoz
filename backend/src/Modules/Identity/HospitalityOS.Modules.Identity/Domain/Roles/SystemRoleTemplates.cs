using System.Collections.Frozen;
using HospitalityOS.BuildingBlocks.Authorization;
using P = HospitalityOS.BuildingBlocks.Authorization.Permissions;

namespace HospitalityOS.Modules.Identity.Domain.Roles;

/// <summary>A named set of permissions that ships with the product (security-and-authorization.md §2–§4).</summary>
internal sealed record RoleTemplate(string Code, string Name, FrozenSet<string> Permissions);

/// <summary>
/// The system role templates, transcribed from the permission matrix (security-and-authorization.md §4). "Own/limited"
/// cells (◐) grant the permission; the limit is a resource-based check in the feature handler. Two ◐ cells are not
/// granted by a template: <c>night-audit.run</c> for REC (only when the property grants it, note 4) and
/// <c>audit.view</c> for PA (only during an impersonation session, note 10). A test compares this class with the matrix.
/// </summary>
internal static class SystemRoleTemplates
{
    public const string PlatformAdmin = "PA";
    public const string Owner = "OW";
    public const string GeneralManager = "GM";
    public const string FrontOfficeManager = "FDM";
    public const string Receptionist = "REC";
    public const string HousekeepingSupervisor = "HKS";
    public const string Housekeeper = "HK";
    public const string MaintenanceSupervisor = "MTS";
    public const string Technician = "TEC";
    public const string FoodAndBeverageManager = "FBM";
    public const string KitchenStaff = "KIT";
    public const string Runner = "SRV";

    private static readonly string[] _everyPropertyStaff =
        [P.WorkOrders.Create, P.Requests.Create, P.Handover.Write, P.Handover.View, P.Notifications.View];

    private static readonly string[] _reservationsAll =
        [P.Reservations.View, P.Reservations.Create, P.Reservations.Modify, P.Reservations.Cancel, P.Reservations.AssignRoom];

    private static readonly string[] _staysAll = [P.Stays.CheckIn, P.Stays.CheckOut, P.Stays.Move, P.Stays.Extend];

    private static readonly FrozenDictionary<string, RoleTemplate> _templates = new RoleTemplate[]
    {
        Template(PlatformAdmin, "Platform Admin", P.Platform.TenantsManage, P.Platform.Impersonate, P.Platform.OutboxManage),
        Template(
            Owner,
            "Owner / Org Admin",
            P.Organization.PropertiesManage, P.Staff.Invite, P.Staff.Manage, P.Roles.Manage, P.PropertySetup.Manage, P.Rates.Manage,
            P.Reservations.View, P.Folio.View, P.Guests.View, P.Guests.Export, P.Guests.Erase, P.Housekeeping.BoardView,
            P.Sla.PoliciesManage, P.Concierge.Configure, P.Concierge.LogsView, P.Automations.Manage, P.Automations.DryRun,
            P.Timeline.View, P.Reports.Operational, P.Reports.Financial, P.Audit.View, P.Notifications.View),
        Template(
            GeneralManager,
            "General Manager",
            [
                .. _reservationsAll, .. _staysAll, .. _everyPropertyStaff,
                P.Staff.Invite, P.Staff.Manage, P.Roles.Manage, P.PropertySetup.Manage, P.Rates.Manage, P.Inventory.Overbook,
                P.NightAudit.Run, P.Folio.View, P.Folio.PostCharge, P.Folio.Reverse, P.Folio.ReverseAboveLimit, P.Payments.Record, P.Guests.View,
                P.Guests.ViewSensitive, P.Guests.Export, P.Guests.Erase, P.Housekeeping.BoardView, P.Housekeeping.TasksAssign,
                P.Housekeeping.TasksInspect, P.WorkOrders.Assign, P.WorkOrders.DeletePhotos, P.Rooms.SetOutOfOrder, P.Requests.Manage, P.Sla.View,
                P.Sla.PoliciesManage, P.Recovery.CasesManage, P.Recovery.Compensate, P.Recovery.ApproveCompensation, P.Menu.Manage, P.Stock.Manage, P.Orders.View,
                P.Orders.CancelDelivered,
                P.Concierge.Configure, P.Concierge.LogsView, P.Automations.Manage, P.Automations.DryRun, P.Timeline.View,
                P.Reports.Operational, P.Reports.Financial, P.Audit.View, P.Handover.Approve,
            ]),
        Template(
            FrontOfficeManager,
            "Front Office Manager",
            [
                .. _reservationsAll, .. _staysAll, .. _everyPropertyStaff,
                P.Staff.Invite, P.Staff.Manage, P.Rates.Manage, P.Inventory.Overbook, P.NightAudit.Run, P.Folio.View,
                P.Folio.PostCharge, P.Folio.Reverse, P.Folio.ReverseAboveLimit, P.Payments.Record, P.Guests.View, P.Guests.ViewSensitive,
                P.Housekeeping.BoardView, P.Requests.Manage, P.Sla.View, P.Recovery.CasesManage, P.Recovery.Compensate, P.Orders.View,
                P.Timeline.View, P.Reports.Operational, P.Reports.Financial, P.Handover.Approve,
            ]),
        Template(
            Receptionist,
            "Receptionist",
            [
                .. _reservationsAll, .. _staysAll, .. _everyPropertyStaff,
                P.Folio.View, P.Folio.PostCharge, P.Folio.Reverse, P.Payments.Record, P.Guests.View, P.Guests.ViewSensitive,
                P.Housekeeping.BoardView, P.Requests.Manage, P.Sla.View, P.Orders.View, P.Timeline.View,
            ]),
        Template(
            HousekeepingSupervisor,
            "Housekeeping Supervisor",
            [
                .. _everyPropertyStaff,
                P.Staff.Invite, P.Staff.Manage, P.Reservations.View, P.Guests.View, P.Housekeeping.BoardView,
                P.Housekeeping.TasksAssign, P.Housekeeping.TasksInspect, P.Housekeeping.TasksExecute, P.Requests.Manage,
                P.Sla.View, P.Timeline.View, P.Reports.Operational, P.Handover.Approve,
            ]),
        Template(Housekeeper, "Housekeeper", [.. _everyPropertyStaff, P.Guests.View, P.Housekeeping.BoardView, P.Housekeeping.TasksExecute]),
        Template(
            MaintenanceSupervisor,
            "Maintenance Supervisor",
            [
                .. _everyPropertyStaff,
                P.Staff.Invite, P.Staff.Manage, P.Housekeeping.BoardView, P.WorkOrders.Assign, P.Rooms.SetOutOfOrder,
                P.WorkOrders.Execute, P.WorkOrders.DeletePhotos, P.Requests.Manage, P.Sla.View, P.Timeline.View, P.Reports.Operational, P.Handover.Approve,
            ]),
        Template(Technician, "Technician", [.. _everyPropertyStaff, P.Housekeeping.BoardView, P.WorkOrders.Execute]),
        Template(
            FoodAndBeverageManager,
            "F&B Manager",
            [
                .. _everyPropertyStaff,
                P.Staff.Invite, P.Staff.Manage, P.Folio.View, P.Folio.PostCharge, P.Guests.View, P.Requests.Manage, P.Sla.View,
                P.Menu.Manage, P.Stock.Manage, P.Orders.View, P.Orders.Deliver, P.Orders.Prepare, P.Orders.CancelDelivered, P.Timeline.View,
                P.Reports.Operational, P.Handover.Approve,
            ]),
        Template(KitchenStaff, "Kitchen Staff", [.. _everyPropertyStaff, P.Orders.View, P.Orders.Deliver, P.Orders.Prepare]),
        Template(Runner, "Service / Runner", [.. _everyPropertyStaff, P.Guests.View, P.Orders.View, P.Orders.Deliver]),
    }.ToFrozenDictionary(template => template.Code, StringComparer.Ordinal);

    public static IReadOnlyCollection<RoleTemplate> All => _templates.Values;

    public static RoleTemplate? Find(string? code) => code is not null && _templates.TryGetValue(code, out var template) ? template : null;

    private static RoleTemplate Template(string code, string name, params string[] permissions)
    {
        var unknown = permissions.Where(permission => !Permissions.All.Contains(permission)).ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException($"Role {code} uses permissions outside the catalog: {string.Join(", ", unknown)}.");
        }

        return new RoleTemplate(code, name, permissions.ToFrozenSet(StringComparer.Ordinal));
    }
}
