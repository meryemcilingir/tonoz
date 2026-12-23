using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Housekeeping.Domain;

internal enum CleaningTaskType
{
    Departure,
    Stayover,
    TouchUp,
    Request,
}

internal enum CleaningTaskStatus
{
    Open,
    Assigned,
    InProgress,
    Deferred,
    Completed,
    Cancelled,

    /// <summary>H6: a stayover of an earlier business date that never started; the new date has its own.</summary>
    Expired,
}

/// <summary>
/// A cleaning task for one room (entities.md). Open → Assigned (supervisor or claim, H3) → InProgress → Completed;
/// not-started tasks may be cancelled or reassigned; a not-started stayover expires when the business date advances (H6). Departure tasks are unique per stay and room (H1), stayover tasks per
/// stay and business date (database indexes).
/// </summary>
internal sealed class CleaningTask
{
    public const int NotesMaxLength = 500;

    private CleaningTask()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public RoomId RoomId { get; private set; }

    public CleaningTaskType Type { get; private set; }

    public CleaningTaskStatus Status { get; private set; }

    public UserId? AssigneeId { get; private set; }

    /// <summary>Simple v0.1 priority (release-scope.md): higher first; see <see cref="Priority"/>.</summary>
    public int PriorityScore { get; private set; }

    public DateTimeOffset? DueBy { get; private set; }

    public Guid? SourceRequestId { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>The stay whose departure or stayover this cleans, when there is one.</summary>
    public Guid? StayId { get; private set; }

    /// <summary>The business date the task belongs to (FrontDesk's, from the triggering event).</summary>
    public DateOnly BusinessDate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: the second of two concurrent claims fails (H3, first wins).</summary>
    public uint RowVersion { get; private set; }

    public bool IsActive => Status is CleaningTaskStatus.Open or CleaningTaskStatus.Assigned or CleaningTaskStatus.InProgress;

    public static CleaningTask Create(
        TenantId tenantId,
        PropertyId propertyId,
        RoomId roomId,
        CleaningTaskType type,
        int priority,
        Guid? stayId,
        DateOnly businessDate,
        DateTimeOffset? dueBy,
        string? notes,
        DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            RoomId = roomId,
            Type = type,
            Status = CleaningTaskStatus.Open,
            PriorityScore = priority,
            StayId = stayId,
            BusinessDate = businessDate,
            DueBy = dueBy,
            Notes = notes,
            CreatedAt = now,
        };

    /// <summary>Assigns or reassigns a task that has not started (H3: supervisors reassign; a claim takes an unassigned one).</summary>
    public void AssignTo(UserId assignee)
    {
        if (Status is not (CleaningTaskStatus.Open or CleaningTaskStatus.Assigned))
        {
            throw new InvalidOperationException("Only a task that has not started can be assigned.");
        }

        AssigneeId = assignee;
        Status = CleaningTaskStatus.Assigned;
    }

    public void Start(DateTimeOffset now)
    {
        if (Status != CleaningTaskStatus.Assigned)
        {
            throw new InvalidOperationException("Only an assigned task can be started.");
        }

        Status = CleaningTaskStatus.InProgress;
        StartedAt = now;
    }

    /// <summary>Completes a started task; returns the minutes from start to completion.</summary>
    public int Complete(DateTimeOffset now)
    {
        if (Status != CleaningTaskStatus.InProgress)
        {
            throw new InvalidOperationException("Only a started task can be completed.");
        }

        Status = CleaningTaskStatus.Completed;
        CompletedAt = now;
        return (int)Math.Max(0, Math.Round((now - StartedAt!.Value).TotalMinutes));
    }

    /// <summary>
    /// The room left the inventory (ADR-0021): every task that is not finished — open, assigned, in progress or deferred —
    /// is cancelled. Returns the status it had, or <see langword="null"/> when it was already finished.
    /// </summary>
    public CleaningTaskStatus? CancelForInactiveRoom()
    {
        if (Status is not (CleaningTaskStatus.Open or CleaningTaskStatus.Assigned or CleaningTaskStatus.InProgress or CleaningTaskStatus.Deferred))
        {
            return null;
        }

        var previous = Status;
        Status = CleaningTaskStatus.Cancelled;
        return previous;
    }

    /// <summary>A task not started yet is no longer needed (stay left, superseded stayover).</summary>
    public bool CancelIfNotStarted()
    {
        if (Status is not (CleaningTaskStatus.Open or CleaningTaskStatus.Assigned))
        {
            return false;
        }

        Status = CleaningTaskStatus.Cancelled;
        return true;
    }

    /// <summary>
    /// H6: a stayover of an earlier business date that has not started (<c>Open</c>/<c>Assigned</c>) is closed as
    /// <c>Expired</c>. A started one is kept; other task types — departures above all — never expire.
    /// </summary>
    public bool ExpireIfNotStarted()
    {
        if (Type != CleaningTaskType.Stayover || Status is not (CleaningTaskStatus.Open or CleaningTaskStatus.Assigned))
        {
            return false;
        }

        Status = CleaningTaskStatus.Expired;
        return true;
    }

    /// <summary>A stay moved: its not-started stayover follows it to the new room.</summary>
    public void MoveTo(RoomId roomId)
    {
        if (Status is CleaningTaskStatus.Open or CleaningTaskStatus.Assigned)
        {
            RoomId = roomId;
        }
    }
}

/// <summary>
/// Simple, deterministic v0.1 priority (release-scope.md; full H5 sequencing in v1.0): departures first, then touch-ups,
/// then stayovers; a VIP stay adds a bonus. Ties are ordered by age (oldest first) when listing. "Arrival today" follows
/// with the task list in 2.2 (owner, 2026-12-13).
/// </summary>
internal static class Priority
{
    public const int VipBonus = 20;

    /// <summary>
    /// Added when the room expects a guest today (task 2.2, H5 v0.1 "arrival today"): a departure for an arriving guest
    /// (80) comes before any other departure (50/70). Computed when the list is read, since assignments change after
    /// the task was created; among such rooms the earliest ETA comes first.
    /// </summary>
    public const int ArrivalBonus = 30;

    public static int Of(CleaningTaskType type, bool vip) => type switch
    {
        CleaningTaskType.Departure => 50,
        CleaningTaskType.TouchUp => 40,
        CleaningTaskType.Request => 30,
        _ => 20,
    } + (vip ? VipBonus : 0);
}
