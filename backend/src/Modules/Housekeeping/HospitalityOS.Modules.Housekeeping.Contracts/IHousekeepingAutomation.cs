using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Housekeeping.Contracts;

/// <summary>
/// What an automation rule may do in Housekeeping (ADR-0035; modules.md §2: Automation → Housekeeping, orchestrator
/// command): the supervisor's own command, in its own unit of work under the caller's idempotency key and automation actor.
/// </summary>
public interface IHousekeepingAutomation
{
    /// <summary>A touch-up task with <paramref name="notes"/> for an active room of the current property (e.g. a linen change); returns the task id.</summary>
    Task<Result<Guid>> CreateTaskAsync(Guid roomId, string notes, CancellationToken cancellationToken);
}
