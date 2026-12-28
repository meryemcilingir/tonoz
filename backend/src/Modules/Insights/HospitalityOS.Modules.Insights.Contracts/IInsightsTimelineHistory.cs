namespace HospitalityOS.Modules.Insights.Contracts;

/// <summary>
/// The Ops Timeline's stored events for the automation dry-run (AU5, ADR-0035 §9; modules.md §3: Automation → Insights,
/// query). Only the payload allow-list of task 2.6 is kept — no guest ids, no staff free text. Runs in the caller's unit of
/// work and tenant context and answers for the current property only.
/// </summary>
public interface IInsightsTimelineHistory
{
    /// <summary>The property's entries of <paramref name="eventType"/> since <paramref name="since"/>, newest first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<TimelineHistoryEntry>> ListAsync(string eventType, DateTimeOffset since, int limit, CancellationToken cancellationToken);
}

/// <summary>One stored event: its id, when, its room number (if any), the allow-listed payload (JSON) and its summary.</summary>
public sealed record TimelineHistoryEntry(Guid EventId, DateTimeOffset OccurredAt, string? RoomNumber, string Payload, string SummaryKey, string SummaryArgs);
