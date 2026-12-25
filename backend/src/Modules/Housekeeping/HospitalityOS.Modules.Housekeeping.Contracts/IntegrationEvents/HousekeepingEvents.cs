using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;

/// <summary>
/// <c>housekeeping.cleaning-task-created</c> v1 (domain-events.md): a departure, stayover or touch-up task. Consumers:
/// Insights, Notifications (assignee). <c>Type</c>: <c>Departure</c>/<c>Stayover</c>/<c>TouchUp</c>/<c>Request</c>.
/// </summary>
public sealed record CleaningTaskCreated(Guid TaskId, Guid RoomId, string Type, int Priority, Guid? SourceRequestId) : IIntegrationEvent
{
    public static string EventType => "housekeeping.cleaning-task-created";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>housekeeping.cleaning-task-assigned</c> v1: a supervisor assigned the task or a housekeeper claimed it (H3).
/// Consumers: Notifications, Insights.
/// </summary>
public sealed record CleaningTaskAssigned(Guid TaskId, Guid RoomId, Guid AssigneeId) : IIntegrationEvent
{
    public static string EventType => "housekeeping.cleaning-task-assigned";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>housekeeping.cleaning-task-completed</c> v1: the room is clean; <c>DurationMinutes</c> from start to completion.
/// Consumers: GuestServices (close request, v0.2), Insights.
/// </summary>
public sealed record CleaningTaskCompleted(Guid TaskId, Guid RoomId, int DurationMinutes, Guid? SourceRequestId) : IIntegrationEvent
{
    public static string EventType => "housekeeping.cleaning-task-completed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>housekeeping.room-cleanliness-changed</c> v1 (H2): <c>State</c> is <c>Dirty</c>/<c>Cleaning</c>/<c>Clean</c>/<c>Inspected</c>.
/// Consumers: Insights (board), Notifications (room ready), FrontDesk (UI hint). <c>ReadyForArrival</c> (additive, task
/// 2.7): the room just became ready (<c>Inspected</c>, or <c>Clean</c> without required inspection) and a guest is
/// expected in it today.
/// </summary>
public sealed record RoomCleanlinessChanged(Guid RoomId, string State, bool ReadyForArrival = false) : IIntegrationEvent
{
    public static string EventType => "housekeeping.room-cleanliness-changed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>housekeeping.cleaning-task-deferred</c> v1 (H4, task 3.3): a task was deferred — Do Not Disturb deferred a stayover
/// that had not started, or the housekeeper left a started one (<c>Reason</c> <c>DND</c>). Consumers: Insights.
/// </summary>
public sealed record CleaningTaskDeferred(Guid TaskId, Guid RoomId, string Reason) : IIntegrationEvent
{
    public const string DoNotDisturb = "DND";

    public static string EventType => "housekeeping.cleaning-task-deferred";

    public static int SchemaVersion => 1;
}
