using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;

/// <summary>
/// <c>guestservices.service-request-created</c> v1 (domain-events.md). <c>Channel</c>: <c>GuestApp</c>/<c>Staff</c>.
/// Consumers: Concierge (translate, 3.6), Insights.
/// </summary>
public sealed record ServiceRequestCreated(Guid RequestId, Guid? StayId, Guid? RoomId, string Category, string Channel, string? Language) : IIntegrationEvent
{
    public static string EventType => "guestservices.service-request-created";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.service-request-routed</c> v1 (S6): the department that carries the request out. Housekeeping creates
/// a request task (or, for <c>EarlyCheckIn</c>, raises the priority of the rooms of <c>ReservationLineIds</c> until
/// <c>RequestedFor</c>); Maintenance creates a work order. <c>Description</c> is the guest's or staff's text (no other
/// personal data). <c>Priority</c>: <c>Normal</c>/<c>High</c>/<c>Urgent</c>.
/// </summary>
public sealed record ServiceRequestRouted(
    Guid RequestId,
    string Department,
    string Category,
    string Priority,
    Guid? RoomId,
    Guid? StayId,
    Guid? ReservationId,
    IReadOnlyList<Guid> ReservationLineIds,
    DateTimeOffset? RequestedFor,
    string? Description) : IIntegrationEvent
{
    public static string EventType => "guestservices.service-request-routed";

    public static int SchemaVersion => 1;
}

/// <summary><c>guestservices.service-request-completed</c> v1 (S2): the SLA clock stopped. Consumers: Insights.</summary>
public sealed record ServiceRequestCompleted(Guid RequestId, int DurationMinutes, bool WithinSla) : IIntegrationEvent
{
    public static string EventType => "guestservices.service-request-completed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.service-request-cancelled</c> v1 (task 3.3): the request is no longer wanted. Housekeeping cancels a
/// request task that has not started and drops an early check-in bonus.
/// </summary>
public sealed record ServiceRequestCancelled(Guid RequestId, string Department, string Category) : IIntegrationEvent
{
    public static string EventType => "guestservices.service-request-cancelled";

    public static int SchemaVersion => 1;
}

/// <summary><c>guestservices.service-request-reopened</c> v1 (S2): a new due time; <c>ReopenCount</c> after the reopen.</summary>
public sealed record ServiceRequestReopened(Guid RequestId, int ReopenCount) : IIntegrationEvent
{
    public static string EventType => "guestservices.service-request-reopened";

    public static int SchemaVersion => 1;
}

/// <summary><c>guestservices.sla-breached</c> v1 (S1): the due time passed before completion. Consumers: Automation, Insights.</summary>
public sealed record SlaBreached(Guid RequestId, string Category, int MinutesLate) : IIntegrationEvent
{
    public static string EventType => "guestservices.sla-breached";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.request-escalated</c> v1 (S3: each level at most once per request). <c>NotifyPermission</c>: whom
/// Notifications tells — level 1 the department's supervisors, level 2 the front office management.
/// </summary>
public sealed record RequestEscalated(Guid RequestId, int Level, string Department, string Category, Guid? RoomId, string NotifyPermission) : IIntegrationEvent
{
    public static string EventType => "guestservices.request-escalated";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.room-privacy-changed</c> v1 (ADR-0005 privacy dimension): <c>State</c> per <see cref="RoomPrivacyStates"/>.
/// Consumers: Housekeeping (H4: defer or resume stayovers, make-up-room priority), Insights (board).
/// </summary>
public sealed record RoomPrivacyChanged(Guid RoomId, string State, Guid? StayId) : IIntegrationEvent
{
    public static string EventType => "guestservices.room-privacy-changed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.welfare-check-due</c> v1 (H4): the room has been Do Not Disturb for the threshold of consecutive days
/// (default 2). Once per DND period. Consumers: Notifications (housekeeping supervisors).
/// </summary>
public sealed record WelfareCheckDue(Guid RoomId, DateOnly DoNotDisturbSince) : IIntegrationEvent
{
    public static string EventType => "guestservices.welfare-check-due";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.request-translated</c> v1 (task 4.10, owner 2026-12-26): how a guest's request text was translated for
/// staff — <c>Status</c> <c>Translated</c> (with the text in <c>Language</c>), <c>NotAllowed</c> (no AiProcessing consent, A8;
/// no text) or <c>Unavailable</c>. Consumers: Maintenance (its own copy for the work order of the request — no synchronous
/// dependency). Carries the guest's words like <c>service-request-routed</c>'s description: never logged.
/// </summary>
public sealed record RequestTranslated(Guid RequestId, string Status, string? Text, string? Language, bool Simulated) : IIntegrationEvent
{
    public static string EventType => "guestservices.request-translated";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.recovery-case-opened</c> v1 (S5, task 4.7): a stay's risk passed the property's threshold; exactly one
/// open case per stay. <c>Signals</c>: the kinds that counted (<c>SlaBreach</c>, <c>Escalation</c>, <c>Repeat</c>,
/// <c>Unresolved</c>, <c>Reopen</c>, <c>NegativeWords</c>). Consumers: Notifications (<c>recovery.cases.manage</c>), Insights.
/// No guest data.
/// </summary>
public sealed record RecoveryCaseOpened(Guid CaseId, Guid StayId, Guid? RoomId, string? RoomNumber, int RiskScore, IReadOnlyList<string> Signals) : IIntegrationEvent
{
    public static string EventType => "guestservices.recovery-case-opened";

    public static int SchemaVersion => 1;
}

/// <summary><c>guestservices.recovery-case-resolved</c> v1 (task 4.7): the case was resolved. Consumers: Insights. The staff's note stays in GuestServices.</summary>
public sealed record RecoveryCaseResolved(Guid CaseId, Guid StayId, string? RoomNumber, int Actions) : IIntegrationEvent
{
    public static string EventType => "guestservices.recovery-case-resolved";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.recovery-compensation-granted</c> v1 (task 4.7, owner 2026-12-27): a recovery credit within the B6
/// limit, or approved by the GM above it. Consumers: Billing — an allowance on the stay's open folio, or a late credit
/// after check-out; once per action (B3).
/// </summary>
public sealed record RecoveryCompensationGranted(Guid ActionId, Guid CaseId, Guid StayId, decimal Amount, string Currency, string Description) : IIntegrationEvent
{
    public static string EventType => "guestservices.recovery-compensation-granted";

    public static int SchemaVersion => 1;
}

/// <summary><c>guestservices.recovery-compensation-requested</c> v1 (task 4.7): a credit above the B6 limit waits for the GM. Consumers: Notifications (<c>recovery.compensation.approve</c>).</summary>
public sealed record RecoveryCompensationRequested(Guid ActionId, Guid CaseId, string? RoomNumber, decimal Amount, string Currency) : IIntegrationEvent
{
    public static string EventType => "guestservices.recovery-compensation-requested";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>guestservices.recovery-credit-owner-alert</c> v1 (owner, 2026-12-28): a general manager granted a credit above the
/// correction limit without a second approval, and above the property's owner alert amount — Notifications tells the owner.
/// </summary>
public sealed record RecoveryCreditOwnerAlert(Guid ActionId, Guid CaseId, string? RoomNumber, decimal Amount, string Currency) : IIntegrationEvent
{
    public static string EventType => "guestservices.recovery-credit-owner-alert";

    public static int SchemaVersion => 1;
}
