using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Dsl;
using HospitalityOS.Modules.Automation.Infrastructure;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HospitalityOS.Modules.Automation.Engine;

/// <summary>
/// The execution engine (task 5.2, automation-engine.md §3, ADR-0035): for one triggering event, every enabled rule of the
/// property on that trigger — conditions (pure, AU1), the causation chain (AU2, AU8), the hourly limits (AU3, AU7), then
/// the actions as the rule's owner (AU9), each step its own unit of work and idempotent (AU10). A rule's failure never
/// stops the other rules of the event.
/// </summary>
internal sealed partial class AutomationEngine(
    AutomationDbContext db,
    IFeatureFlags flags,
    Enrichment enrichment,
    ActionRunner actions,
    ScopeRunner scopes,
    ILogger<AutomationEngine> logger)
{
    public const string RuleInvalidCode = "automation.rule_invalid";
    public const string ConditionErrorCode = "automation.condition_error";

    public async Task RunAsync(TriggerDefinition trigger, JsonElement payload, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(context);
        // Task 5.9: the switch that stops every rule of a hotel (or a group) at once.
        if (context.PropertyId is not { } propertyId || !await flags.IsEnabledAsync(FeatureFlagKeys.Automations, cancellationToken))
        {
            return;
        }

        var rules = await db.Rules.AsNoTracking()
            .Where(rule => rule.PropertyId == propertyId && rule.Trigger == trigger.EventType && rule.IsEnabled && !rule.IsDeleted)
            .OrderBy(rule => rule.CreatedAt).ThenBy(rule => rule.Id)
            .ToListAsync(cancellationToken);
        if (rules.Count == 0)
        {
            return;
        }

        var (depth, chain) = await LineageAsync(context, cancellationToken);
        var values = new EventValues(trigger, payload, enrichment);
        var subjects = new ActionSubjects(
            TriggerDefinition.Id(payload, trigger.RoomPath), TriggerDefinition.Id(payload, trigger.StayPath), TriggerDefinition.Id(payload, trigger.RequestPath));
        var info = new TriggerInfo(
            context.EventId, trigger.EventType, context.OccurredAt, context.CorrelationId, depth, chain, subjects.RoomId, subjects.StayId, subjects.RequestId);
        foreach (var rule in rules)
        {
            await RunRuleAsync(rule, values, info, subjects, cancellationToken);
        }
    }

    /// <summary>AU2: an event an automation caused carries the execution in its envelope; its chain continues here.</summary>
    private async Task<(int Depth, IReadOnlyList<Guid> Chain)> LineageAsync(IntegrationEventContext context, CancellationToken cancellationToken)
    {
        if (context.ActorType != AutomationActor.ActorType || context.ActorId is not { } parentId)
        {
            return (1, []);
        }

        var parent = await db.Executions.AsNoTracking()
            .Where(execution => execution.Id == parentId)
            .Select(execution => new { execution.RuleId, execution.Depth, execution.Chain })
            .FirstOrDefaultAsync(cancellationToken);
        return parent is null ? (2, []) : (parent.Depth + 1, [.. parent.Chain, parent.RuleId]);
    }

    private async Task RunRuleAsync(AutomationRule rule, EventValues values, TriggerInfo trigger, ActionSubjects subjects, CancellationToken cancellationToken)
    {
        var (definition, decided, code) = await DecideAsync(rule, values, trigger, cancellationToken);
        if (definition is null && decided is null)
        {
            return; // the conditions do not hold: nothing to record
        }

        var snapshot = new AutomationRuleSnapshot(rule.Id, rule.Version, rule.Name);
        var correlation = trigger.CorrelationId ?? $"automation:{trigger.EventId:N}";
        var step = new StepContext(correlation, trigger.EventId);
        var started = await scopes.RunAsync(step, services => services.GetRequiredService<IDispatcher>().SendAsync(new StartExecution(snapshot, trigger, decided, code), cancellationToken));
        if (started.IsFailure || started.Value.Status != ExecutionStatus.Running)
        {
            if (started.IsSuccess && started.Value.Created)
            {
                LogSkipped(logger, rule.Id, started.Value.Status, code ?? string.Empty);
            }

            return;
        }

        var context = new ActionContext(started.Value.Id, rule.Name, rule.OwnerId, trigger.EventId, correlation, subjects, rule.Version);
        var results = new List<ActionResult>();
        var stopped = false;
        for (var index = 0; index < definition!.Actions.Count; index++)
        {
            var action = definition.Actions[index];
            if (stopped)
            {
                results.Add(new ActionResult(index, action.Type, ActionOutcome.Skipped, null, null));
                continue;
            }

            var result = await actions.RunAsync(context, action, index, cancellationToken);
            results.Add(result);
            stopped = action.StopOnFailure && result.Outcome != ActionOutcome.Succeeded;
        }

        var finished = await scopes.RunAsync(
            new StepContext(correlation, trigger.EventId, ExecutionId: started.Value.Id),
            services => services.GetRequiredService<IDispatcher>().SendAsync(new FinishExecution(started.Value.Id, results), cancellationToken));
        if (finished.IsSuccess)
        {
            LogExecuted(logger, rule.Id, started.Value.Id, finished.Value);
        }
    }

    /// <summary>
    /// The rule's definition when it should run; or a decided status (AU10 condition failure, AU8 loop, AU2 depth) to record;
    /// or neither when its conditions do not hold.
    /// </summary>
    private async Task<(RuleDefinition? Definition, ExecutionStatus? Decided, string? Code)> DecideAsync(
        AutomationRule rule, EventValues values, TriggerInfo trigger, CancellationToken cancellationToken)
    {
        Result<RuleDefinition> read;
        using (var conditions = rule.Conditions is null ? null : JsonDocument.Parse(rule.Conditions))
        using (var stored = JsonDocument.Parse(rule.Actions))
        {
            read = RuleReader.Read(rule.Trigger, conditions?.RootElement, stored.RootElement);
        }

        if (read.IsFailure)
        {
            LogConditionFailed(logger, rule.Id, RuleInvalidCode);
            return (null, ExecutionStatus.ConditionFailed, RuleInvalidCode);
        }

        bool matched;
        try
        {
            matched = ConditionEvaluator.Evaluate(read.Value.Conditions, await values.ForAsync(read.Value.Conditions, cancellationToken));
        }
        catch (Exception exception) when (exception is ConditionEvaluationException or EnrichmentException)
        {
            LogConditionFailed(logger, rule.Id, ConditionErrorCode);
            return (null, ExecutionStatus.ConditionFailed, ConditionErrorCode);
        }

        if (!matched)
        {
            return (null, null, null);
        }

        if (trigger.Chain.Contains(rule.Id))
        {
            return (null, ExecutionStatus.SkippedLoop, "automation.loop_prevented");
        }

        if (trigger.Depth > AutomationExecution.MaxDepth)
        {
            return (null, ExecutionStatus.SkippedDepth, "automation.depth_exceeded");
        }

        return (read.Value, null, null);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Automation rule {RuleId} skipped: {Status} ({Code})")]
    private static partial void LogSkipped(ILogger logger, Guid ruleId, ExecutionStatus status, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Automation rule {RuleId}: conditions could not be evaluated ({Code})")]
    private static partial void LogConditionFailed(ILogger logger, Guid ruleId, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Automation rule {RuleId} ran as execution {ExecutionId}: {Status}")]
    private static partial void LogExecuted(ILogger logger, Guid ruleId, Guid executionId, ExecutionStatus status);
}

/// <summary>
/// The field values of one triggering event: payload and derived fields at once, enrichment fields resolved once each and
/// only when a rule's conditions use them.
/// </summary>
internal sealed class EventValues(TriggerDefinition trigger, JsonElement payload, Enrichment enrichment)
{
    private readonly Dictionary<string, object?> _values = trigger.ReadValues(payload);
    private readonly HashSet<string> _resolved = new(StringComparer.Ordinal);

    public async Task<IReadOnlyDictionary<string, object?>> ForAsync(Condition? conditions, CancellationToken cancellationToken)
    {
        foreach (var name in Fields(conditions).Where(name => trigger.Field(name)?.Source == FieldSource.Enrichment && !_resolved.Contains(name)))
        {
            _values[name] = await enrichment.ResolveAsync(name, trigger, payload, cancellationToken);
            _resolved.Add(name);
        }

        return _values;
    }

    internal static IEnumerable<string> Fields(Condition? condition) => condition switch
    {
        Comparison comparison => [comparison.Field],
        ConditionGroup group => group.Items.SelectMany(Fields),
        _ => [],
    };
}
