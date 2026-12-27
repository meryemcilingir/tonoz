using System.Collections.Frozen;
using System.Reflection;

namespace HospitalityOS.BuildingBlocks.Authorization;

/// <summary>
/// Every permission of the product, grouped per area (security-and-authorization.md §4). Permissions exist only in
/// code: an endpoint names one of these constants, and a role template is a set of them. A test compares the system
/// role templates with the permission matrix in the documentation.
/// </summary>
/// <remarks>
/// The catalog lives in BuildingBlocks rather than in each module's Contracts because role templates (Identity) need
/// all of them, and Identity may not depend on most modules (modules.md §3). Strings only: no module types.
/// </remarks>
public static class Permissions
{
    private static readonly Lazy<FrozenSet<string>> _all = new(() => typeof(Permissions)
        .GetNestedTypes(BindingFlags.Public)
        .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => (string)field.GetRawConstantValue()!)
        .ToFrozenSet(StringComparer.Ordinal));

    /// <summary>Every permission constant declared below.</summary>
    public static IReadOnlySet<string> All => _all.Value;

    /// <summary>Platform-level permissions are held by platform administrators and need no tenant context.</summary>
    public static bool IsPlatformPermission(string permission) =>
        permission?.StartsWith("platform.", StringComparison.Ordinal) ?? throw new ArgumentNullException(nameof(permission));

    public static class Platform
    {
        public const string TenantsManage = "platform.tenants.manage";
        public const string Impersonate = "platform.impersonate";
        public const string OutboxManage = "platform.outbox.manage";
    }

    public static class Organization
    {
        public const string PropertiesManage = "org.properties.manage";
    }

    public static class Staff
    {
        public const string Invite = "staff.invite";
        public const string Manage = "staff.manage";
    }

    public static class Roles
    {
        public const string Manage = "roles.manage";
    }

    public static class PropertySetup
    {
        public const string Manage = "property.setup.manage";
    }

    public static class Rates
    {
        public const string Manage = "rates.manage";
    }

    public static class Reservations
    {
        public const string View = "reservations.view";
        public const string Create = "reservations.create";
        public const string Modify = "reservations.modify";
        public const string Cancel = "reservations.cancel";
        public const string AssignRoom = "reservations.assign-room";
    }

    public static class Inventory
    {
        public const string Overbook = "inventory.overbook";
    }

    public static class Stays
    {
        public const string CheckIn = "stays.check-in";
        public const string CheckOut = "stays.check-out";
        public const string Move = "stays.move";
        public const string Extend = "stays.extend";
    }

    public static class NightAudit
    {
        public const string Run = "night-audit.run";
    }

    public static class Folio
    {
        public const string View = "folio.view";
        public const string PostCharge = "folio.post-charge";
        public const string Reverse = "folio.reverse";

        /// <summary>B6: reversals above the property's reversal limit (FDM, GM; owner decision 2026-12-13).</summary>
        public const string ReverseAboveLimit = "folio.reverse-above-limit";
    }

    public static class Payments
    {
        public const string Record = "payments.record";
    }

    public static class Guests
    {
        public const string View = "guests.view";
        public const string ViewSensitive = "guests.view-sensitive";
        public const string Export = "guests.export";
        public const string Erase = "guests.erase";
    }

    public static class Housekeeping
    {
        public const string BoardView = "hk.board.view";
        public const string TasksAssign = "hk.tasks.assign";
        public const string TasksInspect = "hk.tasks.inspect";
        public const string TasksExecute = "hk.tasks.execute";
    }

    public static class WorkOrders
    {
        public const string Create = "workorders.create";
        public const string Assign = "workorders.assign";
        public const string Execute = "workorders.execute";

        /// <summary>
        /// Deletes a work order photo with a reason (owner, 2026-12-26): photos can show guests or their belongings, so a
        /// manager must be able to erase one (GDPR). Technicians and reporters cannot. GM, MTS.
        /// </summary>
        public const string DeletePhotos = "workorders.photos.delete";
    }

    public static class Rooms
    {
        public const string SetOutOfOrder = "rooms.set-ooo";
    }

    public static class Requests
    {
        public const string Create = "requests.create";
        public const string Manage = "requests.manage";
    }

    public static class Sla
    {
        public const string View = "sla.view";
        public const string PoliciesManage = "sla.policies.manage";
    }

    public static class Recovery
    {
        public const string CasesManage = "recovery.cases.manage";

        /// <summary>A recovery credit on the guest's folio (task 4.7, owner 2026-12-27): money, up to the B6 limit (GM, FDM).</summary>
        public const string Compensate = "recovery.compensate";

        /// <summary>Approves a recovery credit above the property's limit (GM only, owner 2026-12-27).</summary>
        public const string ApproveCompensation = "recovery.compensation.approve";
    }

    public static class Menu
    {
        public const string Manage = "menu.manage";
    }

    public static class Stock
    {
        public const string Manage = "stock.manage";
    }

    public static class Orders
    {
        public const string View = "orders.view";
        /// <summary>The delivery steps: picked up, delivered (task 3.4; owner, 2026-12-25).</summary>
        public const string Deliver = "orders.deliver";

        /// <summary>The kitchen's steps: accept, reject, start preparing, ready (task 3.4; owner, 2026-12-25).</summary>
        public const string Prepare = "orders.prepare";

        /// <summary>Cancels a delivered order (a complaint): Billing reverses its room charge, D3 (task 3.5; GM, FBM).</summary>
        public const string CancelDelivered = "orders.cancel-delivered";
    }

    public static class Concierge
    {
        public const string Configure = "concierge.configure";
        public const string LogsView = "concierge.logs.view";
    }

    public static class Automations
    {
        public const string Manage = "automations.manage";
        public const string DryRun = "automations.dry-run";
    }

    public static class Timeline
    {
        public const string View = "timeline.view";
    }

    public static class Reports
    {
        public const string Operational = "reports.operational";
        public const string Financial = "reports.financial";
    }

    public static class Audit
    {
        public const string View = "audit.view";
    }

    public static class Handover
    {
        public const string Write = "handover.write";
        public const string View = "handover.view";

        /// <summary>Approves a shift handover, once, never one's own (task 3.9): the department supervisors and the GM.</summary>
        public const string Approve = "handover.approve";
    }

    /// <summary>Own in-app notifications: bell and panel (task 2.7). Every staff role of a tenant.</summary>
    public static class Notifications
    {
        public const string View = "notifications.view";
    }
}
