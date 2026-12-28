using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Notifications.Domain;

/// <summary>Kinds of v0.1 notifications (task 2.7). The text is an i18n key on the client: <c>notifications.kind.&lt;kind&gt;</c>.</summary>
internal static class NotificationKinds
{
    /// <summary>A cleaning task was assigned to the recipient (or a touch-up after a failed inspection).</summary>
    public const string TaskAssigned = "task-assigned";

    /// <summary>A work order was assigned to the recipient.</summary>
    public const string WorkOrderAssigned = "work-order-assigned";

    /// <summary>An out-of-order/out-of-service period or lost inventory conflicts with reservations (M2) — front desk.</summary>
    public const string Conflict = "conflict";

    /// <summary>A room is ready for the guest expected in it today — front desk.</summary>
    public const string RoomReady = "room-ready";

    /// <summary>The work order linked to a blocked room is done; return the room to service? — maintenance supervisors.</summary>
    public const string ReturnToService = "return-to-service";

    /// <summary>A room has been out of service, without an end, for the property's threshold or longer — supervisors.</summary>
    public const string OutOfServiceProlonged = "oos-prolonged";

    /// <summary>A guest request passed its SLA (task 3.3): level 1 to the department's supervisors, level 2 to front office management.</summary>
    public const string RequestEscalated = "request-escalated";

    /// <summary>H4: a room has been on Do Not Disturb for two days — check on the guest (task 3.3).</summary>
    public const string WelfareCheck = "welfare-check";

    /// <summary>A stock item reached its low threshold (task 3.4) — holders of <c>stock.manage</c>.</summary>
    public const string StockLow = "stock-low";

    /// <summary>An order was cancelled after preparation started because the guest checked out: an unbilled loss (task 3.4) — <c>menu.manage</c>.</summary>
    public const string DiningLoss = "dining-loss";

    /// <summary>Task 3.5 (B7): an amount reached a stay after check-out — the front desk follows it up.</summary>
    public const string LateCharge = "late-charge";

    /// <summary>Task 3.9: a shift handover waits for approval — whoever may approve it (<c>handover.approve</c>), not its author.</summary>
    public const string HandoverPosted = "handover-posted";

    /// <summary>Task 3.9: the author's handover was approved.</summary>
    public const string HandoverApproved = "handover-approved";

    /// <summary>A11 (task 4.1): a guest wrote emergency words in the concierge chat — urgent, to the front desk.</summary>
    public const string GuestEmergency = "guest-emergency";

    /// <summary>Task 4.2: a guest confirmed "pass to reception" in the concierge chat (a Reception request with the guest's words).</summary>
    public const string ConciergeHandover = "concierge-handover";

    /// <summary>Task 4.2: a guest asked for a late check-out in the concierge chat; reception decides.</summary>
    public const string LateCheckOutRequest = "late-check-out-request";

    /// <summary>Task 4.3 (A5): a chat order above the stay's daily limit waits for reception's approval.</summary>
    public const string ConciergeOrderApproval = "concierge-order-approval";

    /// <summary>Task 4.7 (S5): a stay's risk passed the threshold — a recovery case is open.</summary>
    public const string RecoveryCaseOpened = "recovery-case-opened";

    /// <summary>Task 4.7: a recovery credit above the B6 limit waits for the GM.</summary>
    public const string RecoveryCreditApproval = "recovery-credit-approval";

    /// <summary>Owner, 2026-12-28: a general manager's own credit above the limit and above the owner alert amount.</summary>
    public const string RecoveryCreditOwnerAlert = "recovery-credit-owner-alert";

    /// <summary>ADR-0035 (task 5.2): an automation rule tells a group of colleagues something (rule name, message, room).</summary>
    public const string Automation = "automation";

    /// <summary>AU2 (task 5.2): a rule was stopped before it could run in a loop or too deep — automation managers.</summary>
    public const string AutomationLoopPrevented = "automation-loop-prevented";
}

/// <summary>
/// One in-app notification for one staff member (entities.md: Notification). Carries no personal data: the client builds
/// the text from <see cref="Kind"/> and <see cref="Parameters"/> (room number, dates, counts) in the user's language.
/// </summary>
internal sealed class Notification
{
    private Notification()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public UserId RecipientId { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    /// <summary><c>critical</c>, <c>warning</c> or <c>info</c> (colour = meaning in the panel).</summary>
    public string Severity { get; private set; } = string.Empty;

    public Dictionary<string, string> Parameters { get; private set; } = [];

    /// <summary>Staff app route the notification opens, e.g. <c>/reservations/{id}</c>.</summary>
    public string? Link { get; private set; }

    /// <summary>The integration event it came from (one notification per event and recipient).</summary>
    public Guid SourceEventId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Create(
        TenantId tenantId,
        PropertyId propertyId,
        UserId recipientId,
        string kind,
        string severity,
        Dictionary<string, string> parameters,
        string? link,
        Guid sourceEventId,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            RecipientId = recipientId,
            Kind = kind,
            Severity = severity,
            Parameters = parameters,
            Link = link,
            SourceEventId = sourceEventId,
            CreatedAt = now,
        };

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}
