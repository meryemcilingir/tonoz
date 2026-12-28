using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Insights.Contracts;
using HospitalityOS.Modules.Insights.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Insights.Features.Timeline;

/// <summary><see cref="IInsightsTimelineHistory"/>: a read of the timeline entries of the current property (T1, T2 by the filter and RLS).</summary>
internal sealed class TimelineHistory(InsightsDbContext db, ITenantContext tenant) : IInsightsTimelineHistory
{
    public async Task<IReadOnlyList<TimelineHistoryEntry>> ListAsync(string eventType, DateTimeOffset since, int limit, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return [];
        }

        return await db.Timeline.AsNoTracking()
            .Where(entry => entry.PropertyId == propertyId && entry.Type == eventType && entry.OccurredAt >= since)
            .OrderByDescending(entry => entry.Sequence)
            .Take(Math.Clamp(limit, 1, 5000))
            .Select(entry => new TimelineHistoryEntry(entry.EventId, entry.OccurredAt, entry.RoomNumber, entry.Payload, entry.SummaryKey, entry.SummaryArgs))
            .ToListAsync(cancellationToken);
    }
}
