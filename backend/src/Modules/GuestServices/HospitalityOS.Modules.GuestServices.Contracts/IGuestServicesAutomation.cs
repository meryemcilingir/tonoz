using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.GuestServices.Contracts;

/// <summary>
/// What an automation rule may do in GuestServices (ADR-0035; modules.md §2: Automation → GuestServices, orchestrator
/// commands) and one query for its enrichment fields. Each command is the same one staff use — validation, routing (S6),
/// SLA (S1) — in its own unit of work: call it outside one, in a scope whose idempotency key and automation actor the
/// caller set. The rule's owner's permission is checked by the caller before (AU9).
/// </summary>
public interface IGuestServicesAutomation
{
    /// <summary>
    /// A request for the in-house stay of <paramref name="roomId"/> (the staff command <c>CreateServiceRequest</c>, channel
    /// <c>Automation</c>). <paramref name="category"/>: <c>Towels</c>, <c>Amenities</c>, <c>Cleaning</c>,
    /// <c>MaintenanceIssue</c>, <c>Other</c> (the last two need a description). Fails with
    /// <c>guest-services.no_stay_in_room</c> when nobody is in the room. Returns the request id.
    /// </summary>
    Task<Result<Guid>> CreateRequestAsync(Guid roomId, string category, string? description, CancellationToken cancellationToken);

    /// <summary>Sets an open request's priority (<c>Normal</c>, <c>High</c>, <c>Urgent</c>); a closed or unknown request fails.</summary>
    Task<Result> SetPriorityAsync(Guid requestId, string priority, CancellationToken cancellationToken);

    /// <summary>How many requests of <paramref name="category"/> the stay made since <paramref name="since"/> (every channel but Automation).</summary>
    Task<int> CountStayRequestsAsync(Guid stayId, string category, DateTimeOffset since, CancellationToken cancellationToken);
}
