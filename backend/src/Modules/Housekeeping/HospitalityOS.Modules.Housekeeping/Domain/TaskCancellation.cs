using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Housekeeping.Domain;

/// <summary>
/// Why an open task was cancelled by the system rather than by a person: today only <see cref="RoomDeactivated"/>
/// (ADR-0021, owner 2026-12-23). Audited: the insert writes an audit entry, so the cancellation is never silent.
/// </summary>
[Audited]
internal sealed class TaskCancellation
{
    public const string RoomDeactivated = "room deactivated";

    public const int ReasonMaxLength = 100;

    private TaskCancellation()
    {
        Reason = string.Empty;
        PreviousStatus = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid CleaningTaskId { get; private set; }

    public RoomId RoomId { get; private set; }

    /// <summary>The task's status before it was cancelled (<c>Open</c>, <c>Assigned</c>, <c>InProgress</c>, <c>Deferred</c>).</summary>
    public string PreviousStatus { get; private set; }

    public string Reason { get; private set; }

    public DateTimeOffset CancelledAt { get; private set; }

    public static TaskCancellation Record(CleaningTask task, CleaningTaskStatus previousStatus, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = task.TenantId,
            PropertyId = task.PropertyId,
            CleaningTaskId = task.Id,
            RoomId = task.RoomId,
            PreviousStatus = previousStatus.ToString(),
            Reason = reason,
            CancelledAt = now,
        };
    }
}
