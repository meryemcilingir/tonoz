using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Maintenance.Domain;

internal enum WorkOrderCategory
{
    Hvac,
    Plumbing,
    Electrical,
    Furniture,
    Other,
}

internal enum WorkOrderPriority
{
    Low,
    Normal,
    High,
    Urgent,
}

internal enum WorkOrderStatus
{
    Open,
    Assigned,
    InProgress,
    OnHold,
    Completed,
    Cancelled,
}

/// <summary>
/// A repair job for a room or another location (entities.md). Open → Assigned (supervisor) → InProgress (assignee) →
/// Completed. Completing it never returns a room to service by itself (owner, 2026-12-13): that is an explicit M5 step.
/// </summary>
internal sealed class WorkOrder
{
    public const int TextMaxLength = 500;
    public const int LocationMaxLength = 100;

    private WorkOrder()
    {
        Description = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public RoomId? RoomId { get; private set; }

    public string? Location { get; private set; }

    public WorkOrderCategory Category { get; private set; }

    public WorkOrderPriority Priority { get; private set; }

    public WorkOrderStatus Status { get; private set; }

    public string Description { get; private set; }

    public UserId? AssigneeId { get; private set; }

    public UserId? ReportedBy { get; private set; }

    public Guid? SourceRequestId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Task 5.5: the automation run that created it (execution; rule name and version when its own action did), if any.</summary>
    public Guid? AutomationExecutionId { get; private set; }

    public string? AutomationRuleName { get; private set; }

    public int? AutomationRuleVersion { get; private set; }

    public AutomationOrigin? Automation => AutomationExecutionId is { } execution ? new AutomationOrigin(execution, AutomationRuleName, AutomationRuleVersion) : null;

    /// <summary>Records the automation run that created it (once; nothing outside an automation's scope).</summary>
    public void MarkCreatedBy(AutomationOrigin? origin)
    {
        if (origin is null || AutomationExecutionId is not null)
        {
            return;
        }

        AutomationExecutionId = origin.ExecutionId;
        AutomationRuleName = origin.RuleName is { Length: > 120 } name ? name[..120] : origin.RuleName;
        AutomationRuleVersion = origin.RuleVersion;
    }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint RowVersion { get; private set; }

    public static WorkOrder Report(
        TenantId tenantId,
        PropertyId propertyId,
        RoomId? roomId,
        string? location,
        WorkOrderCategory category,
        WorkOrderPriority priority,
        string description,
        UserId? reportedBy,
        DateTimeOffset now,
        Guid? sourceRequestId = null) => new()
        {
            SourceRequestId = sourceRequestId,
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            RoomId = roomId,
            Location = location,
            Category = category,
            Priority = priority,
            Status = WorkOrderStatus.Open,
            Description = description,
            ReportedBy = reportedBy,
            CreatedAt = now,
        };

    public bool CanBeAssigned => Status is WorkOrderStatus.Open or WorkOrderStatus.Assigned;

    public void AssignTo(UserId assignee)
    {
        if (!CanBeAssigned)
        {
            throw new InvalidOperationException("Only a work order that has not started can be assigned.");
        }

        AssigneeId = assignee;
        Status = WorkOrderStatus.Assigned;
    }

    public void Start(DateTimeOffset now)
    {
        if (Status != WorkOrderStatus.Assigned)
        {
            throw new InvalidOperationException("Only an assigned work order can be started.");
        }

        Status = WorkOrderStatus.InProgress;
        StartedAt = now;
    }

    public void Complete(DateTimeOffset now)
    {
        if (Status is not (WorkOrderStatus.Assigned or WorkOrderStatus.InProgress))
        {
            throw new InvalidOperationException("Only an assigned or started work order can be completed.");
        }

        Status = WorkOrderStatus.Completed;
        StartedAt ??= now;
        CompletedAt = now;
    }
}
