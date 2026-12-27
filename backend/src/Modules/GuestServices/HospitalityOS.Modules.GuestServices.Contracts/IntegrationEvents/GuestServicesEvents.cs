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
