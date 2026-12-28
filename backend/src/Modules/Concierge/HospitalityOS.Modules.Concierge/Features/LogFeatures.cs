using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Concierge.Features;

// A7 (task 4.6): the concierge log for managers (concierge.logs.view — sensitive: OW, GM). Conversations as the provider saw
// them — the redacted text only —, every proposal, confirmation, execution and rejection, limits, emergencies, tokens and
// the provider's time. Never the guest's own words: the guest app and the request queue are where those are read.

/// <summary>A conversation in the log list: the room, how it went, and when.</summary>
internal sealed record ConversationSummaryResponse(
    Guid Id, string? Room, string Language, DateTimeOffset StartedAt, DateTimeOffset LastMessageAt, int Messages, int Proposals, int Executed, int Rejected,
    int NotKnown, int LimitHits, int Emergencies);

/// <summary>Filters: <c>Emergency</c>, <c>NotKnown</c>, <c>LimitReached</c>, <c>Rejected</c>, <c>Executed</c> — conversations with at least one.</summary>
internal sealed record ListConciergeConversations(DateOnly? From, DateOnly? To, string? Outcome, int Page) : IQuery<Result<ConversationPageResponse>>
{
    public const int PageSize = 30;
}

internal sealed record ConversationPageResponse(IReadOnlyList<ConversationSummaryResponse> Items, bool HasMore);

internal sealed class ListConciergeConversationsHandler(ConciergeDbContext db, ITenantContext tenant, IPropertySetupApi setup) : IQueryHandler<ListConciergeConversations, Result<ConversationPageResponse>>
{
    public async Task<Result<ConversationPageResponse>> HandleAsync(ListConciergeConversations request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        // Dates are the property's calendar days (owner, 2026-12-28), like every other screen.
        var zone = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.TimeZoneId;
        var conversations = db.Conversations.AsNoTracking().Where(row => row.PropertyId == propertyId);
        if (request.From is { } from)
        {
            var start = LocalDays.Start(from, zone);
            conversations = conversations.Where(row => row.LastMessageAt >= start);
        }

        if (request.To is { } to)
        {
            var end = LocalDays.Start(to.AddDays(1), zone);
            conversations = conversations.Where(row => row.CreatedAt < end);
        }

        conversations = request.Outcome switch
        {
            "Emergency" => conversations.Where(row => db.Messages.Any(message => message.ConversationId == row.Id && message.Kind == MessageKind.Emergency)),
            "NotKnown" => conversations.Where(row => db.Messages.Any(message => message.ConversationId == row.Id && message.Kind == MessageKind.NotKnown)),
            "LimitReached" => conversations.Where(row => db.Messages.Any(message => message.ConversationId == row.Id && message.Kind == MessageKind.LimitReached)),
            "Rejected" => conversations.Where(row => db.Invocations.Any(invocation => invocation.ConversationId == row.Id && invocation.Status == InvocationStatus.Rejected)),
            "Executed" => conversations.Where(row => db.Invocations.Any(invocation => invocation.ConversationId == row.Id && invocation.Details != null && invocation.Status == InvocationStatus.Executed)),
            _ => conversations,
        };

        var page = Math.Max(0, request.Page);
        var rows = await conversations
            .OrderByDescending(row => row.LastMessageAt).ThenByDescending(row => row.Id)
            .Skip(page * ListConciergeConversations.PageSize)
            .Take(ListConciergeConversations.PageSize + 1)
            .Select(row => new ConversationSummaryResponse(
                row.Id,
                row.RoomNumber,
                row.Language,
                row.CreatedAt,
                row.LastMessageAt,
                db.Messages.Count(message => message.ConversationId == row.Id),
                db.Invocations.Count(invocation => invocation.ConversationId == row.Id && invocation.Details != null),
                db.Invocations.Count(invocation => invocation.ConversationId == row.Id && invocation.Details != null && invocation.Status == InvocationStatus.Executed),
                db.Invocations.Count(invocation => invocation.ConversationId == row.Id && invocation.Status == InvocationStatus.Rejected),
                db.Messages.Count(message => message.ConversationId == row.Id && message.Kind == MessageKind.NotKnown),
                db.Messages.Count(message => message.ConversationId == row.Id && message.Kind == MessageKind.LimitReached),
                db.Messages.Count(message => message.ConversationId == row.Id && message.Kind == MessageKind.Emergency)))
            .ToListAsync(cancellationToken);
        return new ConversationPageResponse([.. rows.Take(ListConciergeConversations.PageSize)], rows.Count > ListConciergeConversations.PageSize);
    }
}

/// <summary>A message of the log: the redacted text (A6), who wrote it, the provider, tokens and time.</summary>
internal sealed record LogMessageResponse(Guid Id, string Role, string Kind, string Text, string? Provider, bool Simulated, int InputTokens, int OutputTokens, int ProviderMilliseconds, DateTimeOffset CreatedAt);

/// <summary>A tool call of the log: its status, why it failed or was refused, the card (redacted again) and the outcome.</summary>
internal sealed record LogInvocationResponse(
    Guid Id, Guid? MessageId, string Tool, string Status, string? FailureCode, JsonElement Arguments, JsonElement? Details, JsonElement? Result, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt,
    DateTimeOffset? ExecutedAt);

internal sealed record ConversationLogResponse(ConversationSummaryResponse Summary, IReadOnlyList<LogMessageResponse> Messages, IReadOnlyList<LogInvocationResponse> Invocations);

internal sealed record GetConciergeConversation(Guid ConversationId) : IQuery<Result<ConversationLogResponse>>;

internal sealed class GetConciergeConversationHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : IQueryHandler<GetConciergeConversation, Result<ConversationLogResponse>>
{
    public async Task<Result<ConversationLogResponse>> HandleAsync(GetConciergeConversation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var conversation = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.ConversationId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (conversation is null)
        {
            return ConciergeErrors.ConversationNotFound;
        }

        var messages = await db.Messages.AsNoTracking().Where(row => row.ConversationId == conversation.Id).OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToListAsync(cancellationToken);
        var invocations = await db.Invocations.AsNoTracking().Where(row => row.ConversationId == conversation.Id).OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        var summary = new ConversationSummaryResponse(
            conversation.Id, conversation.RoomNumber, conversation.Language, conversation.CreatedAt, conversation.LastMessageAt, messages.Count,
            invocations.Count(row => row.Details != null), invocations.Count(row => row.Details != null && row.Status == InvocationStatus.Executed),
            invocations.Count(row => row.Status == InvocationStatus.Rejected), messages.Count(row => row.Kind == MessageKind.NotKnown),
            messages.Count(row => row.Kind == MessageKind.LimitReached), messages.Count(row => row.Kind == MessageKind.Emergency));
        return new ConversationLogResponse(
            summary,
            [.. messages.Select(row => new LogMessageResponse(row.Id, row.Role.ToString(), row.Kind.ToString(), row.RedactedText, row.Provider, row.Simulated, row.InputTokens, row.OutputTokens, row.ProviderMilliseconds, row.CreatedAt))],
            [.. invocations.Select(row => new LogInvocationResponse(
                row.Id,
                row.MessageId,
                row.Tool,
                (row.Status == InvocationStatus.Proposed && row.ExpiresAt <= now ? InvocationStatus.Expired : row.Status).ToString(),
                row.FailureCode,
                Redacted(row.Arguments),
                row.Details is null ? null : Redacted(row.Details),
                row.Result is null ? null : JsonDocument.Parse(row.Result).RootElement.Clone(),
                row.CreatedAt,
                row.DecidedAt,
                row.ExecutedAt))]);
    }

    /// <summary>The guest's words inside a card or arguments (a request's description, a handover's summary) are redacted for the log (A6).</summary>
    private static JsonElement Redacted(string json)
    {
        try
        {
            return JsonDocument.Parse(TextRedactor.Redact(json).Text).RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonDocument.Parse("{}").RootElement.Clone();
        }
    }
}

/// <summary>One calendar day of the property (owner, 2026-12-28): chats, outcomes, tokens and the provider's time (A7).</summary>
internal sealed record ConciergeDayResponse(
    DateOnly Day, int Conversations, int GuestMessages, int NotKnown, int Emergencies, int LimitHits, int Proposals, int Executed, int Rejected, int Expired, int Cancelled,
    long InputTokens, long OutputTokens, int? AverageMilliseconds, int? P95Milliseconds);

internal sealed record ConciergeMetricsResponse(IReadOnlyList<ConciergeDayResponse> Days, long TenantTokensToday, long TenantDailyTokenCap);

internal sealed record GetConciergeMetrics(int Days) : IQuery<Result<ConciergeMetricsResponse>>
{
    public const int MaxDays = 31;
}

internal sealed class GetConciergeMetricsHandler(
    ConciergeDbContext db, ITenantContext tenant, IPropertySetupApi setup, IClock clock, Microsoft.Extensions.Options.IOptions<AiOptions> options)
    : IQueryHandler<GetConciergeMetrics, Result<ConciergeMetricsResponse>>
{
    public async Task<Result<ConciergeMetricsResponse>> HandleAsync(GetConciergeMetrics request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var days = Math.Clamp(request.Days, 1, GetConciergeMetrics.MaxDays);
        var zone = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.TimeZoneId;
        var today = LocalDays.Of(clock.UtcNow, zone);
        var first = today.AddDays(1 - days);
        var since = LocalDays.Start(first, zone);
        var messages = await db.Messages.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.CreatedAt >= since)
            .Select(row => new { row.ConversationId, row.Role, row.Kind, row.ProviderMilliseconds, row.InputTokens, row.OutputTokens, row.CreatedAt })
            .ToListAsync(cancellationToken);
        var invocations = await db.Invocations.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.CreatedAt >= since)
            .Select(row => new { row.Status, row.ExpiresAt, HasCard = row.Details != null, row.CreatedAt })
            .ToListAsync(cancellationToken);
        // The tenant's daily cap counts UTC days (A5, 4.3); the per-day numbers come from the messages, by the property's days.
        var utcToday = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var tenantToday = await db.TokenUsage.AsNoTracking().Where(row => row.Day == utcToday).SumAsync(row => (long?)(row.InputTokens + row.OutputTokens), cancellationToken) ?? 0;
        var now = clock.UtcNow;

        var result = new List<ConciergeDayResponse>();
        for (var day = first; day <= today; day = day.AddDays(1))
        {
            var dayMessages = messages.Where(row => LocalDays.Of(row.CreatedAt, zone) == day).ToList();
            var dayInvocations = invocations.Where(row => LocalDays.Of(row.CreatedAt, zone) == day).ToList();
            var timed = dayMessages.Where(row => row.ProviderMilliseconds > 0).Select(row => row.ProviderMilliseconds).Order().ToList();

            result.Add(new ConciergeDayResponse(
                day,
                dayMessages.Select(row => row.ConversationId).Distinct().Count(),
                dayMessages.Count(row => row.Role == MessageRole.Guest),
                dayMessages.Count(row => row.Kind == MessageKind.NotKnown),
                dayMessages.Count(row => row.Kind == MessageKind.Emergency),
                dayMessages.Count(row => row.Kind == MessageKind.LimitReached),
                dayInvocations.Count(row => row.HasCard),
                dayInvocations.Count(row => row.HasCard && row.Status == InvocationStatus.Executed),
                dayInvocations.Count(row => row.Status == InvocationStatus.Rejected),
                dayInvocations.Count(row => row.Status == InvocationStatus.Expired || (row.Status == InvocationStatus.Proposed && row.ExpiresAt <= now)),
                dayInvocations.Count(row => row.Status == InvocationStatus.Cancelled),
                dayMessages.Sum(row => row.InputTokens),
                dayMessages.Sum(row => row.OutputTokens),
                timed.Count == 0 ? null : (int)timed.Average(),
                timed.Count == 0 ? null : timed[(int)Math.Ceiling(timed.Count * 0.95) - 1]));
        }

        return new ConciergeMetricsResponse(result, tenantToday, options.Value.Limits.TenantDailyTokens);
    }
}

/// <summary>The property's calendar days for the log (owner, 2026-12-28): a day of an instant, and a day's first instant in UTC.</summary>
internal static class LocalDays
{
    public static DateOnly Of(DateTimeOffset instant, string? timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone(timeZoneId)).DateTime);

    public static DateTimeOffset Start(DateOnly day, string? timeZoneId)
    {
        var zone = Zone(timeZoneId);
        var midnight = day.ToDateTime(TimeOnly.MinValue);

        // Npgsql writes timestamptz parameters only as UTC.
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    private static TimeZoneInfo Zone(string? timeZoneId) => TimeZoneInfo.FindSystemTimeZoneById(timeZoneId ?? "UTC");
}
