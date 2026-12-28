namespace HospitalityOS.BuildingBlocks.Messaging;

/// <summary>
/// The automation execution the current scope works for (ADR-0035 §5, AU2). Set by the Automation module for the scope
/// of each action, and by the messaging infrastructure for a consumer handling an event an automation caused: every event
/// published in such a scope carries the actor <see cref="ActorType"/> and the execution id, so the causation chain of an
/// automation stays visible however many modules it passes through.
/// </summary>
public sealed class AutomationActor
{
    /// <summary>The envelope's <c>actor_type</c> of events an automation caused (domain-events.md §1).</summary>
    public const string ActorType = "Automation";

    public Guid? ExecutionId { get; private set; }

    /// <summary>The rule's name and version — known in the scope of the rule's own action, not further downstream.</summary>
    public string? RuleName { get; private set; }

    public int? RuleVersion { get; private set; }

    /// <summary>What the scope's work was created by, for "created by automation" (task 5.5); <see langword="null"/> outside one.</summary>
    public AutomationOrigin? Origin => ExecutionId is { } execution ? new AutomationOrigin(execution, RuleName, RuleVersion) : null;

    public void Set(Guid executionId, string? ruleName = null, int? ruleVersion = null)
    {
        if (ExecutionId is not null && ExecutionId != executionId)
        {
            throw new InvalidOperationException("The automation execution is already set for this scope.");
        }

        ExecutionId = executionId;
        RuleName ??= ruleName;
        RuleVersion ??= ruleVersion;
    }
}

/// <summary>
/// Task 5.5 (automation-engine.md §6): the automation run that created a request, task or work order — its execution and,
/// when the rule's own action created it, the rule's name and version. Screens show "Created by automation" with it.
/// </summary>
public sealed record AutomationOrigin(Guid ExecutionId, string? RuleName, int? RuleVersion);
