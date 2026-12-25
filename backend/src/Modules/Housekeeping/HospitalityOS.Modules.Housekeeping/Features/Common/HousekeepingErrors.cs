using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Housekeeping.Features.Common;

/// <summary>Expected failures of the Housekeeping features (codes <c>housekeeping.*</c>).</summary>
internal static class HousekeepingErrors
{
    public static readonly Error TaskNotFound = Error.NotFound("housekeeping.task_not_found", "The cleaning task does not exist.");

    public static readonly Error NotYourTask = Error.Forbidden(
        "housekeeping.not_your_task",
        "Only the housekeeper the task is assigned to can start or complete it (H3).");

    public static readonly Error AlreadyClaimed = Error.Conflict(
        "housekeeping.task_already_claimed",
        "Someone else claimed or changed this task first; reload the list (H3).");

    public static readonly Error TaskNotAssignable = Error.BusinessRule(
        "housekeeping.task_not_assignable",
        "Only a task that has not started can be assigned.");

    public static readonly Error InvalidTaskTransition = Error.BusinessRule(
        "housekeeping.invalid_task_transition",
        "The task is not in a state that allows this step (assigned → started → completed).");

    public static readonly Error InvalidCleanlinessTransition = Error.BusinessRule(
        "housekeeping.invalid_cleanliness_transition",
        "The room's cleanliness does not allow this step (H2: Dirty → Cleaning → Clean → Inspected).");

    public static readonly Error NotInspectable = Error.BusinessRule(
        "housekeeping.not_inspectable",
        "Only a completed task whose room is still clean can be inspected.");

    public static readonly Error AlreadyInspected = Error.Conflict("housekeeping.already_inspected", "This task has already been inspected.");

    public static readonly Error AssigneeNotEligible = Error.BusinessRule(
        "housekeeping.assignee_not_eligible",
        "This person cannot be assigned cleaning tasks in this hotel.");

    public static readonly Error RoomNotDoNotDisturb = Error.BusinessRule(
        "housekeeping.room_not_dnd",
        "Only a task in a room on Do Not Disturb can be left for later; complete it instead.");

    public static readonly Error ConcurrentChange = Error.Conflict(
        "housekeeping.concurrent_change",
        "The room or task changed at the same time; reload and try again.");
}
