using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.Guests.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Concierge.Features;

// ---------- A5: chat orders above the daily limit wait for reception (task 4.3) ----------

/// <summary>An order waiting for reception: the room, what the guest confirmed (the server's card) and since when.</summary>
internal sealed record OrderApprovalResponse(Guid Id, string? Room, JsonElement Details, DateTimeOffset ConfirmedAt);

/// <summary>Reception's list (<c>folio.post-charge</c>: whoever may charge a room ◆), oldest first.</summary>
internal sealed record ListOrderApprovals : IQuery<Result<IReadOnlyList<OrderApprovalResponse>>>;

internal sealed class ListOrderApprovalsHandler(ConciergeDbContext db, ITenantContext tenant) : IQueryHandler<ListOrderApprovals, Result<IReadOnlyList<OrderApprovalResponse>>>
{
    public async Task<Result<IReadOnlyList<OrderApprovalResponse>>> HandleAsync(ListOrderApprovals request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var waiting = await db.Invocations.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.Status == InvocationStatus.AwaitingReception)
            .OrderBy(row => row.DecidedAt)
            .ToListAsync(cancellationToken);
        return waiting.Select(row =>
        {
            var details = JsonDocument.Parse(row.Details ?? "{}").RootElement.Clone();
            var room = details.TryGetProperty("room", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return new OrderApprovalResponse(row.Id, room, details, row.DecidedAt ?? row.CreatedAt);
        }).ToList();
    }
}

/// <summary>Reception approves (A5): the order runs as if just confirmed — under the invocation's own key (A4).</summary>
internal sealed record ApproveChatOrder(Guid InvocationId) : ICommand<Result<Guid>>, IIdempotentCommand;

internal sealed class ApproveChatOrderHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<ApproveChatOrder, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(ApproveChatOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invocation = await db.Invocations.SingleOrDefaultAsync(row => row.Id == request.InvocationId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (invocation is null)
        {
            return ConciergeErrors.InvocationNotFound;
        }

        if (invocation.Status is InvocationStatus.Confirmed or InvocationStatus.Executed)
        {
            return invocation.StayId;
        }

        if (!invocation.Approve(clock.UtcNow))
        {
            return ConciergeErrors.ProposalClosed;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConciergeErrors.ProposalClosed;
        }

        return invocation.StayId;
    }
}

/// <summary>Reception declines (A5): nothing is ordered; the guest reads it in the chat.</summary>
internal sealed record DeclineChatOrder(Guid InvocationId) : ICommand<Result>;

internal sealed class DeclineChatOrderHandler(ConciergeDbContext db, ITenantContext tenant, HospitalityOS.BuildingBlocks.Realtime.IRealtimeNotifier notifier, IClock clock) : ICommandHandler<DeclineChatOrder, Result>
{
    public async Task<Result> HandleAsync(DeclineChatOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invocation = await db.Invocations.SingleOrDefaultAsync(row => row.Id == request.InvocationId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (invocation is null)
        {
            return ConciergeErrors.InvocationNotFound;
        }

        var now = clock.UtcNow;
        if (invocation.Status != InvocationStatus.AwaitingReception || !invocation.Cancel(now))
        {
            return ConciergeErrors.ProposalClosed;
        }

        var conversation = await db.Conversations.SingleAsync(row => row.Id == invocation.ConversationId, cancellationToken);
        var text = ConciergeTexts.Get(ConciergeTexts.OrderDeclined, conversation.Language);
        db.Messages.Add(ChatMessage.FromAssistant(conversation, MessageKind.Text, text, text, conversation.Language, null, false, 0, 0, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConciergeErrors.ProposalClosed;
        }

        await notifier.NotifyStayAsync(invocation.StayId, new HospitalityOS.BuildingBlocks.Realtime.RealtimeMessage(Contracts.ConciergeMessageTypes.ChatChanged, new { }), cancellationToken);
        return Result.Success();
    }
}

// ---------- A12: transcripts are kept 30 days and erased with the guest ----------

/// <summary>
/// A12 (owner, 2026-12-27): daily per property, messages and tool invocations older than 30 days are deleted, then the
/// conversations left without messages. Token usage (no personal data) stays for the metrics.
/// </summary>
internal sealed record PruneChats : ICommand<Result>
{
    public const string JobName = "concierge.chat-retention";

    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);
}

internal sealed class PruneChatsHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<PruneChats, Result>
{
    public async Task<Result> HandleAsync(PruneChats request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var before = clock.UtcNow - PruneChats.Retention;
        await db.Messages.Where(row => row.PropertyId == propertyId && row.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);

        // A proposal still waiting for reception is kept until it is decided.
        await db.Invocations
            .Where(row => row.PropertyId == propertyId && row.CreatedAt < before && row.Status != InvocationStatus.AwaitingReception)
            .ExecuteDeleteAsync(cancellationToken);
        await db.Conversations
            .Where(row => row.PropertyId == propertyId && row.LastMessageAt < before
                && !db.Messages.Any(message => message.ConversationId == row.Id) && !db.Invocations.Any(invocation => invocation.ConversationId == row.Id))
            .ExecuteDeleteAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// A12: the guest's erasure (GDPR, <c>guests.guest-data-erased</c>) deletes the chats of the guest's reservations at
/// once — messages, tool invocations (their arguments may hold the guest's words) and the conversations.
/// </summary>
internal sealed class GuestDataErasedConsumer(ConciergeDbContext db) : IIntegrationEventHandler<GuestDataErased>
{
    public async Task HandleAsync(GuestDataErased integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var reservations = integrationEvent.ReservationIds.ToList();
        if (reservations.Count == 0)
        {
            return;
        }

        var conversations = await db.Conversations.Where(row => reservations.Contains(row.ReservationId)).Select(row => row.Id).ToListAsync(cancellationToken);
        if (conversations.Count == 0)
        {
            return;
        }

        await db.Messages.Where(row => conversations.Contains(row.ConversationId)).ExecuteDeleteAsync(cancellationToken);
        await db.Invocations.Where(row => conversations.Contains(row.ConversationId)).ExecuteDeleteAsync(cancellationToken);
        await db.Conversations.Where(row => conversations.Contains(row.Id)).ExecuteDeleteAsync(cancellationToken);
    }
}
