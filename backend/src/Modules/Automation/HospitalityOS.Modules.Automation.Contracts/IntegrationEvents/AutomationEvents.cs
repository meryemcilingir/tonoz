using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.Automation.Contracts.IntegrationEvents;

/// <summary>
/// <c>automation.rule-executed</c> v1 (AU4, ADR-0035): a rule ran for a triggering event. <c>Status</c>: <c>Succeeded</c>,
/// <c>PartiallyFailed</c>, <c>Failed</c>, <c>SkippedRateLimit</c> or <c>ConditionFailed</c>. Consumers: Insights
/// (timeline). Never a trigger itself (AU2). <c>RoomId</c>: the triggering event's room, if any (the timeline's room filter); <c>RuleName</c>: the rule's name when it ran (a label, shown in the summary, never in the payload).
/// </summary>
public sealed record RuleExecuted(
    Guid ExecutionId, Guid RuleId, int Version, string TriggerEventType, string Status, int Depth, int ActionsSucceeded, int ActionsFailed, Guid? RoomId = null, string? RuleName = null)
    : IIntegrationEvent
{
    public static string EventType => "automation.rule-executed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>automation.loop-prevented</c> v1 (AU2, AU8): a rule was not run because it was already in the execution's causation
/// chain (<c>Reason</c> <c>Cycle</c>) or the chain was too deep (<c>Depth</c>). Consumers: Insights (timeline).
/// </summary>
public sealed record LoopPrevented(Guid ExecutionId, Guid RuleId, int Depth, string Reason, Guid? RoomId = null, string? RuleName = null) : IIntegrationEvent
{
    public static string EventType => "automation.loop-prevented";

    public static int SchemaVersion => 1;
}
