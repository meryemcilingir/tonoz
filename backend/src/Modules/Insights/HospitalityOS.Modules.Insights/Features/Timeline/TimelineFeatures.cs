using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Insights.Domain;
using HospitalityOS.Modules.Insights.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Insights.Features.Timeline;

/// <remarks>
/// <c>resetRequired</c>: the catch-up after <c>afterSequence</c> is longer than <c>limit</c> or reaches back past the
/// retained entries — the client replaces its list with <c>entries</c> (the latest page) instead of appending (realtime.md §5).
/// <c>hasOlder</c>: entries older than the page exist (with the same filters) — <c>beforeSequence</c> pages back through the
/// 90 days kept (task 5.4a).
/// </remarks>
internal sealed record TimelineResponse(IReadOnlyList<TimelineEntryResponse> Entries, long LatestSequence, bool ResetRequired, bool HasOlder = false);

/// <summary>
/// Filters of the full Ops Timeline (task 5.4a), all optional: the module (<c>frontdesk</c>, …, <c>automation</c>), the actor
/// type (<c>Staff</c>, <c>System</c>, <c>Automation</c>), a room number and a day in the property's time zone.
/// </summary>
internal sealed record TimelineFilter(string? Module, string? Actor, string? Room, DateOnly? Date)
{
    public static readonly TimelineFilter None = new(null, null, null, null);
}

/// <summary>
/// The Ops Timeline of the selected property, oldest first: without <c>afterSequence</c> the latest <c>limit</c> entries;
/// with it the entries after that number (incremental catch-up, realtime.md §5); with <c>beforeSequence</c> the
/// <c>limit</c> entries before that number (older pages). The filters apply to all three.
/// </summary>
internal sealed record GetTimeline(long? AfterSequence, int? Limit, long? BeforeSequence = null, TimelineFilter? Filter = null) : IQuery<Result<TimelineResponse>>;

internal sealed class GetTimelineValidator : AbstractValidator<GetTimeline>
{
    public GetTimelineValidator()
    {
        RuleFor(request => request).Must(request => request.AfterSequence is null || request.BeforeSequence is null).WithMessage("Use afterSequence or beforeSequence, not both.");
        RuleFor(request => request.Filter!.Module).MaximumLength(32).When(request => request.Filter is not null);
        RuleFor(request => request.Filter!.Actor).MaximumLength(32).When(request => request.Filter is not null);
        RuleFor(request => request.Filter!.Room).MaximumLength(16).When(request => request.Filter is not null);
    }
}

internal sealed class GetTimelineHandler(InsightsDbContext db, ITenantContext tenant) : IQueryHandler<GetTimeline, Result<TimelineResponse>>
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    public async Task<Result<TimelineResponse>> HandleAsync(GetTimeline request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var limit = Math.Clamp(request.Limit ?? DefaultLimit, 1, MaxLimit);
        var all = db.Timeline.AsNoTracking().Where(entry => entry.PropertyId == propertyId);
        var entries = await FilterAsync(all, propertyId, request.Filter ?? TimelineFilter.None, cancellationToken);
        // Read before the page: an entry committed in between then shows up in the page, and LatestSequence takes the
        // page's last number — never a number whose entry the client did not receive.
        var latest = await all.MaxAsync(entry => (long?)entry.Sequence, cancellationToken) ?? 0;
        if (request.BeforeSequence is { } before)
        {
            var older = await entries.Where(entry => entry.Sequence < before).OrderByDescending(entry => entry.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
            return new TimelineResponse([.. older.Take(limit).OrderBy(entry => entry.Sequence).Select(TimelineEntryResponse.From)], latest, ResetRequired: false, HasOlder: older.Count > limit);
        }

        if (request.AfterSequence is { } after)
        {
            var oldest = await all.MinAsync(entry => (long?)entry.Sequence, cancellationToken) ?? after + 1;
            var page = await entries.Where(entry => entry.Sequence > after).OrderBy(entry => entry.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
            if (page.Count <= limit && after + 1 >= oldest)
            {
                return Respond([.. page.Select(TimelineEntryResponse.From)], latest, resetRequired: false, hasOlder: false);
            }

            var (reset, resetOlder) = await LatestAsync(entries, limit, cancellationToken);
            return Respond(reset, latest, resetRequired: true, resetOlder);
        }

        var (entriesPage, hasOlder) = await LatestAsync(entries, limit, cancellationToken);
        return Respond(entriesPage, latest, resetRequired: false, hasOlder);
    }

    private async Task<IQueryable<TimelineEntry>> FilterAsync(IQueryable<TimelineEntry> entries, PropertyId propertyId, TimelineFilter filter, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(filter.Module))
        {
            entries = entries.Where(entry => entry.Module == filter.Module);
        }

        if (!string.IsNullOrWhiteSpace(filter.Actor))
        {
            entries = entries.Where(entry => entry.ActorType == filter.Actor);
        }

        if (!string.IsNullOrWhiteSpace(filter.Room))
        {
            var room = filter.Room.Trim();
            entries = entries.Where(entry => entry.RoomNumber == room);
        }

        if (filter.Date is { } date)
        {
            var zoneId = await db.Properties.AsNoTracking().Where(property => property.PropertyId == propertyId).Select(property => property.TimeZoneId).FirstOrDefaultAsync(cancellationToken);
            var zone = zoneId is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(zoneId);
            var from = LocalMidnight(date, zone);
            var to = LocalMidnight(date.AddDays(1), zone);
            entries = entries.Where(entry => entry.OccurredAt >= from && entry.OccurredAt < to);
        }

        return entries;
    }

    private static DateTimeOffset LocalMidnight(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static TimelineResponse Respond(IReadOnlyList<TimelineEntryResponse> entries, long latest, bool resetRequired, bool hasOlder) =>
        new(entries, Math.Max(latest, entries.Count == 0 ? 0 : entries[^1].Sequence), resetRequired, hasOlder);

    private static async Task<(IReadOnlyList<TimelineEntryResponse> Entries, bool HasOlder)> LatestAsync(IQueryable<TimelineEntry> entries, int limit, CancellationToken cancellationToken)
    {
        var rows = await entries.OrderByDescending(entry => entry.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
        return ([.. rows.Take(limit).OrderBy(entry => entry.Sequence).Select(TimelineEntryResponse.From)], rows.Count > limit);
    }
}

/// <summary>
/// The daily retention job (entities.md: 90 days): deletes the property's entries older than
/// <see cref="TimelineEntry.RetentionDays"/>. Dispatched by the scheduled property job in the property's tenant context.
/// </summary>
internal sealed record PruneTimeline : ICommand<Result>;

internal sealed class PruneTimelineHandler(InsightsDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<PruneTimeline, Result>
{
    public async Task<Result> HandleAsync(PruneTimeline request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var cutoff = clock.UtcNow.AddDays(-TimelineEntry.RetentionDays);
        await db.Timeline.Where(entry => entry.PropertyId == propertyId && entry.OccurredAt < cutoff).ExecuteDeleteAsync(cancellationToken);
        return Result.Success();
    }
}

internal static class TimelineEndpoints
{
    /// <summary><c>GET /api/insights/timeline?afterSequence=&amp;beforeSequence=&amp;limit=&amp;module=&amp;actor=&amp;room=&amp;date=</c> (timeline.view).</summary>
    public static void Map(IEndpointRouteBuilder insights) =>
        insights.MapGet(
                "/timeline",
                async (long? afterSequence, long? beforeSequence, int? limit, string? module, string? actor, string? room, DateOnly? date, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new GetTimeline(afterSequence, limit, beforeSequence, new TimelineFilter(module, actor, room, date)), cancellationToken)).ToHttpResult())
            .WithName("GetTimeline")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Timeline.View);
}
