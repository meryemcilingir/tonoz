using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.Concierge.Tools;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.Guests.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Concierge.Features;

// ---------- LoadChatContext ----------

/// <summary>How much of its limits a stay and its tenant used (A5): guest messages today (property's local day), tool calls in the last hour, chat orders today, tenant tokens today (UTC).</summary>
internal sealed record ChatUsage(int GuestMessagesToday, int ToolCallsLastHour, decimal ChatOrdersToday, long TenantTokensToday);

/// <summary>Everything a turn needs, read in one unit of work before the provider is asked (none is held open while it thinks).</summary>
internal sealed record ChatContext(
    Guid StayId,
    Guid ReservationId,
    Guid RoomId,
    string? RoomNumber,
    bool Consent,
    ConciergeSettings Settings,
    Conversation? Conversation,
    IReadOnlyList<AiMessage> History,
    IReadOnlyList<string> RecentGuestTexts,
    string Currency,
    string TimeZoneId,
    string StaffLanguage,
    ChatUsage Usage,
    IReadOnlyList<string> RedactionTerms);

internal sealed record LoadChatContext(Guid StayId) : IQuery<Result<ChatContext>>
{
    /// <summary>Messages of the conversation the provider sees (redacted), newest last.</summary>
    public const int HistoryLength = 12;

    /// <summary>The guest's own last messages in a handover's summary.</summary>
    public const int SummaryLength = 3;
}

internal sealed class LoadChatContextHandler(
    ConciergeDbContext db, ITenantContext tenant, IFrontDeskApi frontDesk, IGuestsApi guests, IPropertySetupApi setup, IClock clock)
    : IQueryHandler<LoadChatContext, Result<ChatContext>>
{
    public async Task<Result<ChatContext>> HandleAsync(LoadChatContext request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || await frontDesk.GetInHouseStayAsync(request.StayId, cancellationToken) is not { } stay)
        {
            return ConciergeErrors.StayNotInHouse;
        }

        var property = await setup.GetSettingsAsync(propertyId, cancellationToken);
        var room = (await setup.GetRoomsAsync(propertyId, cancellationToken)).FirstOrDefault(candidate => candidate.Id.Value == stay.RoomId)?.Number;
        var settings = await db.Settings.AsNoTracking().SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken)
            ?? ConciergeSettings.Defaults(tenant.RequireTenantId(), propertyId);
        var conversation = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(row => row.StayId == request.StayId, cancellationToken);
        var consent = await guests.AllowsAiProcessingAsync(request.StayId, cancellationToken);

        IReadOnlyList<AiMessage> history = [];
        IReadOnlyList<string> recent = [];
        var now = clock.UtcNow;
        var usage = new ChatUsage(0, 0, 0m, 0);
        if (conversation is not null)
        {
            var messages = await db.Messages.AsNoTracking()
                .Where(message => message.ConversationId == conversation.Id)
                .OrderByDescending(message => message.CreatedAt).ThenByDescending(message => message.Id)
                .Take(LoadChatContext.HistoryLength)
                .ToListAsync(cancellationToken);
            messages.Reverse();
            // Emergencies and fixed limit texts are the server's, not a conversation the provider continues.
            history = [.. messages.Where(message => message.Kind is MessageKind.Text or MessageKind.NotKnown)
                .Select(message => message.Role == MessageRole.Guest ? AiMessage.Guest(message.RedactedText) : AiMessage.Assistant(message.RedactedText))];
            recent = [.. messages.Where(message => message.Role == MessageRole.Guest).TakeLast(LoadChatContext.SummaryLength).Select(message => message.Text)];

            var dayStart = LocalDayStart(now, property?.TimeZoneId);
            var hourAgo = now.AddHours(-1);
            var guestToday = await db.Messages.AsNoTracking().CountAsync(message => message.ConversationId == conversation.Id && message.Role == MessageRole.Guest && message.CreatedAt >= dayStart, cancellationToken);
            var toolCalls = await db.Invocations.AsNoTracking().CountAsync(invocation => invocation.ConversationId == conversation.Id && invocation.CreatedAt >= hourAgo, cancellationToken);
            var orders = await db.Invocations.AsNoTracking()
                .Where(invocation => invocation.ConversationId == conversation.Id && invocation.Tool == ToolNames.RoomService && invocation.CreatedAt >= dayStart
                    && (invocation.Status == InvocationStatus.Executed || invocation.Status == InvocationStatus.Confirmed || invocation.Status == InvocationStatus.AwaitingReception))
                .ToListAsync(cancellationToken);
            usage = usage with { GuestMessagesToday = guestToday, ToolCallsLastHour = toolCalls, ChatOrdersToday = orders.Sum(RoomServiceTool.TotalOf) };
        }

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var tokens = await db.TokenUsage.AsNoTracking().Where(row => row.Day == today).SumAsync(row => (long?)(row.InputTokens + row.OutputTokens), cancellationToken) ?? 0;
        return new ChatContext(
            request.StayId, stay.ReservationId, stay.RoomId, room, consent, settings, conversation, history, recent,
            property?.Currency ?? "EUR", property?.TimeZoneId ?? "UTC", property?.DefaultLanguage ?? "en", usage with { TenantTokensToday = tokens },
            (await guests.GetRedactionTermsAsync(request.StayId, cancellationToken)).Terms);
    }

    /// <summary>Midnight of the property's local day containing <paramref name="now"/>, as an instant.</summary>
    internal static DateTimeOffset LocalDayStart(DateTimeOffset now, string? timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId ?? "UTC");
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var midnight = local.Date;
        // Npgsql writes timestamptz parameters only as UTC.
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }
}

// ---------- StartConversation ----------

/// <summary>The stay's conversation, created on its first message; two first messages at once share one (unique per stay).</summary>
internal sealed record StartConversation(Guid StayId, Guid ReservationId, string? RoomNumber, string Language) : ICommand<Result<Conversation>>;

internal sealed class StartConversationHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<StartConversation, Result<Conversation>>
{
    public async Task<Result<Conversation>> HandleAsync(StartConversation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var fresh = Conversation.Start(tenant.RequireTenantId(), propertyId, request.StayId, request.ReservationId, request.RoomNumber, request.Language, clock.UtcNow);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO concierge.conversations (id, tenant_id, property_id, stay_id, reservation_id, room_number, language, created_at, last_message_at)
            VALUES ({fresh.Id}, {fresh.TenantId.Value}, {propertyId.Value}, {request.StayId}, {request.ReservationId}, {request.RoomNumber}, {request.Language}, {fresh.CreatedAt}, {fresh.LastMessageAt})
            ON CONFLICT (tenant_id, stay_id) DO NOTHING
            """,
            cancellationToken);
        return await db.Conversations.AsNoTracking().SingleAsync(row => row.StayId == request.StayId, cancellationToken);
    }
}

// ---------- SaveTurn ----------

/// <summary>A message to store: what the guest wrote or was shown, and the redacted version (A6) for the provider and the log.</summary>
internal sealed record MessageDraft(
    MessageKind Kind, string Text, string Redacted, string? Provider = null, bool Simulated = false, int InputTokens = 0, int OutputTokens = 0, int ProviderMilliseconds = 0, string? Limit = null);

/// <summary>
/// Stores one turn in one unit of work (A7): the guest's message, the reply, every tool call with its outcome, the tokens
/// used (A5) — and for an emergency (A11) <c>concierge.emergency-reported</c> through the outbox, in the same transaction.
/// </summary>
internal sealed record SaveTurn(
    Guid ConversationId, string Language, MessageDraft Guest, MessageDraft Reply, IReadOnlyList<ToolInvocation> Invocations, EmergencyDraft? Emergency) : ICommand<Result<Guid>>;

internal sealed record EmergencyDraft(Guid StayId, Guid RoomId, string? RoomNumber, string Kind);

internal sealed class SaveTurnHandler(ConciergeDbContext db, IIntegrationEventPublisher publisher, IClock clock) : ICommandHandler<SaveTurn, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(SaveTurn request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var conversation = await db.Conversations.SingleOrDefaultAsync(row => row.Id == request.ConversationId, cancellationToken);
        if (conversation is null)
        {
            return ConciergeErrors.StayNotInHouse;
        }

        var now = clock.UtcNow;
        conversation.Touch(request.Language, now);
        var guest = ChatMessage.FromGuest(conversation, request.Guest.Text, request.Guest.Redacted, request.Language, now);
        // The reply sorts after the guest's message even within the same clock tick.
        var reply = ChatMessage.FromAssistant(
            conversation, request.Reply.Kind, request.Reply.Text, request.Reply.Redacted, request.Language, request.Reply.Provider, request.Reply.Simulated,
            request.Reply.InputTokens, request.Reply.OutputTokens, now.AddTicks(1));
        reply.Timed(request.Reply.ProviderMilliseconds);
        db.Messages.AddRange(guest, reply);
        foreach (var invocation in request.Invocations)
        {
            invocation.AttachTo(reply.Id);
            db.Invocations.Add(invocation);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (request.Reply.Provider is { } provider && request.Reply.InputTokens + request.Reply.OutputTokens > 0)
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO concierge.token_usage (id, tenant_id, property_id, day, provider, input_tokens, output_tokens, calls)
                VALUES ({Guid.CreateVersion7(now)}, {conversation.TenantId.Value}, {conversation.PropertyId.Value}, {DateOnly.FromDateTime(now.UtcDateTime)}, {provider},
                        {(long)request.Reply.InputTokens}, {(long)request.Reply.OutputTokens}, 1)
                ON CONFLICT (tenant_id, property_id, day, provider) DO UPDATE
                SET input_tokens = token_usage.input_tokens + EXCLUDED.input_tokens,
                    output_tokens = token_usage.output_tokens + EXCLUDED.output_tokens,
                    calls = token_usage.calls + 1
                """,
                cancellationToken);
        }

        if (request.Emergency is { } emergency)
        {
            await publisher.PublishAsync(new EmergencyReported(emergency.StayId, emergency.RoomId, emergency.RoomNumber, emergency.Kind, request.Language), cancellationToken);
        }

        // A7 on the Ops Timeline (task 4.6): refused tool calls and limits — tool names, codes and the room, never the guest's words.
        foreach (var rejected in request.Invocations.Where(invocation => invocation.Status == InvocationStatus.Rejected))
        {
            await publisher.PublishAsync(new ToolRejected(conversation.StayId, conversation.RoomNumber, rejected.Tool, rejected.FailureCode ?? "unknown"), cancellationToken);
        }

        if (request.Reply.Limit is { } limit)
        {
            await publisher.PublishAsync(new LimitReached(conversation.StayId, conversation.RoomNumber, limit), cancellationToken);
        }

        return reply.Id;
    }
}

// ---------- GetMyConversation (guest) ----------

internal sealed record ChatMessageResponse(Guid Id, string Role, string Kind, string Text, DateTimeOffset CreatedAt);

/// <summary>
/// A side-effect tool call as the guest's card shows it: what the server computed (<c>details</c>), the status — a pending
/// proposal past its 10 minutes reads <c>Expired</c> — and, once done, the result.
/// </summary>
internal sealed record ProposalResponse(Guid Id, Guid? MessageId, string Tool, string Status, JsonElement Details, JsonElement? Result, string? FailureCode, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt);

/// <summary>
/// The guest's chat: <c>consentRequired</c> until the guest allowed AI processing (A13: the opt-in card; nothing was sent),
/// <c>simulated</c> when the simulated provider answers (the app says so), the emergency number (A11), messages oldest first.
/// </summary>
internal sealed record ConversationResponse(
    bool Enabled, bool ConsentRequired, bool Simulated, string EmergencyNumber, IReadOnlyList<ChatMessageResponse> Messages, IReadOnlyList<ProposalResponse> Proposals);

internal sealed record GetMyConversation : IQuery<Result<ConversationResponse>>
{
    /// <summary>Messages the guest app shows (newest).</summary>
    public const int Shown = 60;
}

internal sealed class GetMyConversationHandler(ConciergeDbContext db, ITenantContext tenant, ICurrentGuest guest, IGuestsApi guests, IFrontDeskApi frontDesk, IAiProvider provider, IClock clock)
    : IQueryHandler<GetMyConversation, Result<ConversationResponse>>
{
    public async Task<Result<ConversationResponse>> HandleAsync(GetMyConversation request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId || guest.StayId is not { } stayId || await frontDesk.GetInHouseStayAsync(stayId, cancellationToken) is null)
        {
            return ConciergeErrors.StayNotInHouse;
        }

        var settings = await db.Settings.AsNoTracking().SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken)
            ?? ConciergeSettings.Defaults(tenant.RequireTenantId(), propertyId);
        var consent = await guests.AllowsAiProcessingAsync(stayId, cancellationToken);
        var conversation = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(row => row.StayId == stayId, cancellationToken);
        if (conversation is null)
        {
            return new ConversationResponse(settings.Enabled, !consent, provider.IsSimulated, settings.EmergencyNumber, [], []);
        }

        var messages = await db.Messages.AsNoTracking()
            .Where(message => message.ConversationId == conversation.Id)
            .OrderByDescending(message => message.CreatedAt).ThenByDescending(message => message.Id)
            .Take(GetMyConversation.Shown)
            .ToListAsync(cancellationToken);
        messages.Reverse();
        var shownIds = messages.Select(message => message.Id).ToList();
        var proposals = await db.Invocations.AsNoTracking()
            .Where(invocation => invocation.ConversationId == conversation.Id && invocation.MessageId != null && shownIds.Contains(invocation.MessageId.Value) && invocation.Details != null)
            .OrderBy(invocation => invocation.CreatedAt)
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        return new ConversationResponse(
            settings.Enabled,
            !consent,
            provider.IsSimulated,
            settings.EmergencyNumber,
            [.. messages.Select(message => new ChatMessageResponse(message.Id, message.Role.ToString(), message.Kind.ToString(), message.Text, message.CreatedAt))],
            [.. proposals.Select(invocation => ProposalViews.From(invocation, now))]);
    }
}

internal static class ProposalViews
{
    public static ProposalResponse From(ToolInvocation invocation, DateTimeOffset now)
    {
        var status = invocation.Status == InvocationStatus.Proposed && invocation.ExpiresAt <= now ? InvocationStatus.Expired : invocation.Status;
        return new ProposalResponse(
            invocation.Id,
            invocation.MessageId,
            invocation.Tool,
            status.ToString(),
            JsonDocument.Parse(invocation.Details ?? "{}").RootElement.Clone(),
            invocation.Result is null ? null : JsonDocument.Parse(invocation.Result).RootElement.Clone(),
            invocation.FailureCode,
            invocation.CreatedAt,
            invocation.ExpiresAt);
    }
}
