using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Automation.Domain;

/// <summary>
/// What became of a rule for one triggering event (entities.md: AutomationExecution). <c>Running</c> while its actions run
/// (resumable, ADR-0035 §6); the others are final.
/// </summary>
internal enum ExecutionStatus
{
    Running,
    Succeeded,
    PartiallyFailed,
    Failed,

    /// <summary>AU3/AU7: the rule's or the property's hourly limit was reached.</summary>
    SkippedRateLimit,

    /// <summary>AU8 at run time: the rule was already in the execution's causation chain.</summary>
    SkippedLoop,

    /// <summary>AU2: the chain was deeper than <see cref="AutomationExecution.MaxDepth"/>.</summary>
    SkippedDepth,

    /// <summary>AU10: the conditions could not be evaluated (an enrichment failed, the stored rule no longer fits the catalog).</summary>
    ConditionFailed,
}

/// <summary>What became of one action.</summary>
internal enum ActionOutcome
{
    Succeeded,
    Failed,

    /// <summary>AU9: the rule's owner no longer holds the action's permission.</summary>
    Denied,

    /// <summary>An earlier action marked <c>stopOnFailure</c> failed.</summary>
    Skipped,
}

/// <summary>One action's result: <paramref name="EntityId"/> is what it created (request, task, work order), <paramref name="Code"/> why it failed.</summary>
internal sealed record ActionResult(int Index, string Type, ActionOutcome Outcome, string? Code, Guid? EntityId);

/// <summary>
/// One rule run for one triggering event (AU4, AU10): unique per (tenant, rule, trigger event), so a duplicate delivery or a
/// retry finds it instead of running again. Carries the rule's version, the causation chain (AU2) and every action's result.
/// Audited.
/// </summary>
[Audited]
internal sealed class AutomationExecution
{
    /// <summary>AU2: an execution deeper than this is not run.</summary>
    public const int MaxDepth = 3;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private AutomationExecution()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RuleId { get; private set; }

    public int RuleVersion { get; private set; }

    /// <summary>The rule's name when it ran (a later rename does not rewrite history).</summary>
    public string RuleName { get; private set; } = string.Empty;

    public Guid TriggerEventId { get; private set; }

    public string TriggerEventType { get; private set; } = string.Empty;

    public DateTimeOffset TriggerOccurredAt { get; private set; }

    public string? CorrelationId { get; private set; }

    /// <summary>1 for an event a person or the system caused; the parent's depth + 1 for an event an automation caused.</summary>
    public int Depth { get; private set; }

    /// <summary>The rules of the executions that led here, oldest first (AU8 at run time).</summary>
    public List<Guid> Chain { get; private set; } = [];

    public ExecutionStatus Status { get; private set; }

    /// <summary>Why it was skipped or failed (an error code), if it was.</summary>
    public string? Code { get; private set; }

    /// <summary>The actions' results as a JSON array (<c>jsonb</c>); read them with <see cref="Results"/>.</summary>
    public string ResultsJson { get; private set; } = "[]";

    public IReadOnlyList<ActionResult> Results => JsonSerializer.Deserialize<List<ActionResult>>(ResultsJson, _json) ?? [];

    public Guid? RoomId { get; private set; }

    public Guid? StayId { get; private set; }

    public Guid? RequestId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public bool IsFinished => Status != ExecutionStatus.Running;

    public static AutomationExecution Start(
        TenantId tenantId,
        PropertyId propertyId,
        AutomationRuleSnapshot rule,
        TriggerInfo trigger,
        ExecutionStatus status,
        string? code,
        DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            RuleId = rule.Id,
            RuleVersion = rule.Version,
            RuleName = rule.Name,
            TriggerEventId = trigger.EventId,
            TriggerEventType = trigger.EventType,
            TriggerOccurredAt = trigger.OccurredAt,
            CorrelationId = trigger.CorrelationId,
            Depth = trigger.Depth,
            Chain = [.. trigger.Chain],
            Status = status,
            Code = code,
            RoomId = trigger.RoomId,
            StayId = trigger.StayId,
            RequestId = trigger.RequestId,
            CreatedAt = now,
            FinishedAt = status == ExecutionStatus.Running ? null : now,
        };

    /// <summary>Records the actions' results: succeeded, failed or partly failed.</summary>
    public bool Finish(IReadOnlyList<ActionResult> results, DateTimeOffset now)
    {
        if (IsFinished)
        {
            return false;
        }

        ArgumentNullException.ThrowIfNull(results);
        ResultsJson = JsonSerializer.Serialize(results, _json);
        var succeeded = results.Count(result => result.Outcome == ActionOutcome.Succeeded);
        Status = succeeded == results.Count ? ExecutionStatus.Succeeded : succeeded == 0 ? ExecutionStatus.Failed : ExecutionStatus.PartiallyFailed;
        FinishedAt = now;
        return true;
    }
}

/// <summary>The rule as an execution records it.</summary>
internal sealed record AutomationRuleSnapshot(Guid Id, int Version, string Name);

/// <summary>The triggering event as an execution records it, with its causation chain and subjects.</summary>
internal sealed record TriggerInfo(
    Guid EventId, string EventType, DateTimeOffset OccurredAt, string? CorrelationId, int Depth, IReadOnlyList<Guid> Chain, Guid? RoomId, Guid? StayId, Guid? RequestId);
