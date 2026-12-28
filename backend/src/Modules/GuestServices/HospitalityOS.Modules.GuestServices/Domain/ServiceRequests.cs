using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.GuestServices.Contracts;

namespace HospitalityOS.Modules.GuestServices.Domain;

/// <summary>What a request is about. Guests choose from the first five; <see cref="EarlyCheckIn"/> is staff-only.</summary>
internal enum RequestCategory
{
    Towels,
    Amenities,
    Cleaning,
    MaintenanceIssue,
    Other,

    /// <summary>An arriving reservation wants its room early (task 3.3): routed to Housekeeping, due at the wanted time.</summary>
    EarlyCheckIn,

    /// <summary>The concierge's handover to a person (task 4.2, ADR-0033 §5): the front office, with a conversation summary.</summary>
    Reception,

    /// <summary>A guest asks to leave later (task 4.2): the front office decides — the concierge never grants it.</summary>
    LateCheckOut,
}

/// <summary>The department that carries a request out (S6).</summary>
internal enum RequestDepartment
{
    Housekeeping,
    Maintenance,
    FrontOffice,
}

internal enum RequestChannel
{
    GuestApp,
    Staff,

    /// <summary>Confirmed by the guest in the concierge chat (task 4.2); limited like the guest app (S7).</summary>
    Concierge,

    /// <summary>
    /// Created by an automation rule (ADR-0035) through the staff command, as its owner may: not the guest's words, so
    /// never a repeat or unhappy-words signal of recovery (S4).
    /// </summary>
    Automation,
}

/// <summary>
/// Open (front office works on it directly) or Routed (a task or work order is being created) → InProgress → Completed;
/// Cancelled while not completed. A completed request can be reopened (S2).
/// </summary>
internal enum RequestStatus
{
    Open,
    Routed,
    InProgress,
    Completed,
    Cancelled,
}

internal enum RequestPriority
{
    Normal,
    High,
    Urgent,
}

/// <summary>
/// The category catalogue: default department (S6: a property may route a category elsewhere; a category without a
/// route goes to the front desk), default SLA (S1) and whether a guest may choose it.
/// </summary>
internal static class RequestCatalog
{
    public static readonly IReadOnlyList<RequestCategory> GuestCategories =
        [RequestCategory.Towels, RequestCategory.Amenities, RequestCategory.Cleaning, RequestCategory.MaintenanceIssue, RequestCategory.Other];

    /// <summary>The built-in route; <see langword="null"/>: none, so the front desk takes it (S6).</summary>
    public static RequestDepartment? DefaultRoute(RequestCategory category) => category switch
    {
        RequestCategory.Towels or RequestCategory.Amenities or RequestCategory.Cleaning or RequestCategory.EarlyCheckIn => RequestDepartment.Housekeeping,
        RequestCategory.MaintenanceIssue => RequestDepartment.Maintenance,
        _ => null,
    };

    /// <summary>Minutes from creation to due (S1) when the property has no policy of its own.</summary>
    public static int DefaultTargetMinutes(RequestCategory category) => category switch
    {
        RequestCategory.Towels or RequestCategory.Amenities => 20,
        RequestCategory.Cleaning => 45,
        RequestCategory.MaintenanceIssue => 30,
        RequestCategory.EarlyCheckIn => 60,
        RequestCategory.Reception => 15,
        RequestCategory.LateCheckOut => 60,
        _ => 30,
    };

    /// <summary>Minutes after the breach until level 2 when the property has no policy of its own.</summary>
    public const int DefaultLevel2AfterMinutes = 30;

    public static string ToText(this RequestDepartment department) => department switch
    {
        RequestDepartment.Housekeeping => RequestDepartments.Housekeeping,
        RequestDepartment.Maintenance => RequestDepartments.Maintenance,
        _ => RequestDepartments.FrontOffice,
    };
}

/// <summary>
/// A guest or staff request (entities.md, GuestServices). The SLA is fixed at creation (S1): <see cref="DueAt"/> is the
/// creation instant plus the policy's minutes — real elapsed minutes (owner, 2026-12-25), so a business-date change, the
/// property's time zone or a daylight-saving change never moves it; screens show it in the property's local time. An
/// early check-in is due at the wanted time. Completion stops the clock (S2); a reopen starts a new one and counts.
/// </summary>
internal sealed class ServiceRequest
{
    public const int DescriptionMaxLength = 500;

    private ServiceRequest()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid? StayId { get; private set; }

    public Guid? RoomId { get; private set; }

    /// <summary>Early check-in: the arriving reservation and its lines (rooms may still change until arrival).</summary>
    public Guid? ReservationId { get; private set; }

    public List<Guid> ReservationLineIds { get; private set; } = [];

    public RequestCategory Category { get; private set; }

    public string? Description { get; private set; }

    /// <summary>The guest app's language when the guest wrote it (translation, task 3.6).</summary>
    public string? Language { get; private set; }

    public RequestChannel Channel { get; private set; }

    public RequestStatus Status { get; private set; }

    public RequestDepartment Department { get; private set; }

    /// <summary>The task or work order that carries it out, once the department created it.</summary>
    public Guid? RoutedEntityId { get; private set; }

    public RequestPriority Priority { get; private set; }

    /// <summary>Early check-in: when the guest wants the room.</summary>
    public DateTimeOffset? RequestedFor { get; private set; }

    /// <summary>The SLA snapshot (S1): minutes to due and minutes after the breach to level 2.</summary>
    public int TargetMinutes { get; private set; }

    public int Level2AfterMinutes { get; private set; }

    public DateTimeOffset DueAt { get; private set; }

    public DateTimeOffset? BreachedAt { get; private set; }

    /// <summary>Highest escalation level fired (0: none). The levels themselves are rows, unique per request (S3).</summary>
    public int EscalationLevel { get; private set; }

    public int ReopenCount { get; private set; }

    public UserId? CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the current SLA clock started (creation, or the last reopen).</summary>
    public DateTimeOffset ClockStartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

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

    /// <summary>PostgreSQL <c>xmin</c>: concurrent changes of one request — the second fails.</summary>
    public uint RowVersion { get; private set; }

    public bool IsActive => Status is RequestStatus.Open or RequestStatus.Routed or RequestStatus.InProgress;

    public static ServiceRequest Create(
        TenantId tenantId,
        PropertyId propertyId,
        RequestCategory category,
        RequestDepartment department,
        RequestChannel channel,
        RequestPriority priority,
        string? description,
        string? language,
        Guid? stayId,
        Guid? roomId,
        Guid? reservationId,
        IReadOnlyList<Guid> lineIds,
        DateTimeOffset? requestedFor,
        int targetMinutes,
        int level2AfterMinutes,
        UserId? createdBy,
        DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            Category = category,
            Department = department,
            Channel = channel,
            Priority = priority,
            Description = description,
            Language = language,
            StayId = stayId,
            RoomId = roomId,
            ReservationId = reservationId,
            ReservationLineIds = [.. lineIds],
            RequestedFor = requestedFor,
            TargetMinutes = targetMinutes,
            Level2AfterMinutes = level2AfterMinutes,
            Status = department == RequestDepartment.FrontOffice ? RequestStatus.Open : RequestStatus.Routed,
            DueAt = requestedFor ?? now.AddMinutes(targetMinutes),
            CreatedBy = createdBy,
            CreatedAt = now,
            ClockStartedAt = now,
        };

    /// <summary>The department created the task or work order for it.</summary>
    public void LinkRoutedEntity(Guid entityId)
    {
        if (IsActive && RoutedEntityId is null)
        {
            RoutedEntityId = entityId;
        }
    }

    public bool Start()
    {
        if (Status is not (RequestStatus.Open or RequestStatus.Routed))
        {
            return false;
        }

        Status = RequestStatus.InProgress;
        return true;
    }

    /// <summary>Stops the SLA clock (S2). Returns the minutes since the clock started, or <see langword="null"/> when not active.</summary>
    public int? Complete(DateTimeOffset now)
    {
        if (!IsActive)
        {
            return null;
        }

        Status = RequestStatus.Completed;
        CompletedAt = now;
        return (int)Math.Max(0, Math.Round((now - ClockStartedAt).TotalMinutes));
    }

    public bool WithinSla => CompletedAt is { } completed && completed <= DueAt;

    public bool Cancel(DateTimeOffset now)
    {
        if (!IsActive)
        {
            return false;
        }

        Status = RequestStatus.Cancelled;
        CancelledAt = now;
        return true;
    }

    /// <summary>
    /// S2: a completed request starts a new SLA clock with the same policy minutes and counts the reopen. A breach of the
    /// earlier clock is cleared (the new clock may breach again); escalation levels already fired stay fired (S3).
    /// </summary>
    public bool Reopen(DateTimeOffset now)
    {
        if (Status != RequestStatus.Completed)
        {
            return false;
        }

        // Routed again: the department's earlier task or work order is finished, a new one carries the reopen.
        Status = Department == RequestDepartment.FrontOffice ? RequestStatus.Open : RequestStatus.Routed;
        RoutedEntityId = null;
        ReopenCount++;
        ClockStartedAt = now;
        DueAt = now.AddMinutes(TargetMinutes);
        BreachedAt = null;
        CompletedAt = null;
        return true;
    }

    public void MarkBreached(DateTimeOffset now) => BreachedAt ??= now;

    /// <summary>A manager or an automation raises (or lowers) the request's priority while it is open (ADR-0035).</summary>
    public bool SetPriority(RequestPriority priority)
    {
        if (!IsActive || Priority == priority)
        {
            return false;
        }

        Priority = priority;
        return true;
    }

    public void RaiseEscalationLevel(int level) => EscalationLevel = Math.Max(EscalationLevel, level);
}

/// <summary>S3: one row per fired escalation level of a request; the primary key makes a second firing impossible.</summary>
internal sealed class RequestEscalation
{
    private RequestEscalation()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RequestId { get; private set; }

    public int Level { get; private set; }

    public DateTimeOffset FiredAt { get; private set; }
}

/// <summary>A property's SLA for a category (S1), managed with <c>sla.policies.manage</c>. Missing: the catalogue default. Audited.</summary>
[Audited]
internal sealed class SlaPolicy
{
    public const int MinMinutes = 5;
    public const int MaxMinutes = 24 * 60;

    private SlaPolicy()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public RequestCategory Category { get; private set; }

    public int TargetMinutes { get; private set; }

    public int Level2AfterMinutes { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public UserId? UpdatedBy { get; private set; }

    public static SlaPolicy Create(TenantId tenantId, PropertyId propertyId, RequestCategory category) =>
        new() { TenantId = tenantId, PropertyId = propertyId, Category = category };

    public void Set(int targetMinutes, int level2AfterMinutes, UserId? by, DateTimeOffset now)
    {
        TargetMinutes = targetMinutes;
        Level2AfterMinutes = level2AfterMinutes;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}

/// <summary>A property's route for a category (S6). Missing: the catalogue default, and without one the front desk. Audited.</summary>
[Audited]
internal sealed class CategoryRoute
{
    private CategoryRoute()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public RequestCategory Category { get; private set; }

    public RequestDepartment Department { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public UserId? UpdatedBy { get; private set; }

    public static CategoryRoute Create(TenantId tenantId, PropertyId propertyId, RequestCategory category) =>
        new() { TenantId = tenantId, PropertyId = propertyId, Category = category };

    public void Set(RequestDepartment department, UserId? by, DateTimeOffset now)
    {
        Department = department;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}

/// <summary>
/// One row per stay that ever asked from the guest app: the per-stay limit locks it (<c>FOR UPDATE</c>), counts and inserts
/// under that lock, so two concurrent requests cannot both pass the limit (owner, 2026-12-25).
/// </summary>
internal sealed class StayRequestGate
{
    private StayRequestGate()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid StayId { get; private set; }
}
