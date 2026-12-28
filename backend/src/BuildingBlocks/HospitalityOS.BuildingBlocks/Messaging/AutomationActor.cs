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

    public void Set(Guid executionId)
    {
        if (ExecutionId is not null && ExecutionId != executionId)
        {
            throw new InvalidOperationException("The automation execution is already set for this scope.");
        }

        ExecutionId = executionId;
    }
}
