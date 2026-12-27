using System.Globalization;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.Concierge.Tools;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HospitalityOS.Modules.Concierge.Features;

// Task 4.2 (A3, A4, ADR-0033): a proposal becomes an action only through the guest's tap on Confirm — never through text
// ("yes" is just a message). Three steps, each its own unit of work, so a crash between them is resumed by confirming again:
//   1. ConfirmProposal (Idempotency-Key): Proposed → Confirmed, within the 10 minutes, only for the session's stay.
//   2. The tool runs in a scope of its own under the invocation's key concierge:{conversation}:{invocation} (A4): the
//      module's own idempotent command, so a repeated confirm or a retry after a crash never acts twice.
//   3. RecordExecution: Executed/Failed, and the outcome as an assistant message in the guest's language.

/// <summary>Where a proposal stands after the guest's confirmation.</summary>
internal sealed record ConfirmOutcome(Guid InvocationId, string Status);

/// <summary>Step 1 — the guest's tap on Confirm (<c>Idempotency-Key</c>; rule E5 lists "confirm tool invocation").</summary>
internal sealed record ConfirmProposal(Guid InvocationId) : ICommand<Result<ConfirmOutcome>>, IIdempotentCommand;

internal sealed class ConfirmProposalHandler(
    ConciergeDbContext db, ICurrentGuest guest, IPropertySetupApi setup, IIntegrationEventPublisher publisher, IClock clock) : ICommandHandler<ConfirmProposal, Result<ConfirmOutcome>>
{
    public async Task<Result<ConfirmOutcome>> HandleAsync(ConfirmProposal request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A1: only a proposal of the session's own stay — another guest's id answers as unknown.
        var invocation = await db.Invocations.SingleOrDefaultAsync(row => row.Id == request.InvocationId && row.StayId == guest.StayId && row.Details != null, cancellationToken);
        if (invocation is null)
        {
            return ConciergeErrors.InvocationNotFound;
        }

        var now = clock.UtcNow;
        switch (invocation.Status)
        {
            // Confirmed already (a second tap, or a retry after a crash): step 2 runs again under the same key — never twice.
            case InvocationStatus.Confirmed or InvocationStatus.Executed or InvocationStatus.Failed or InvocationStatus.AwaitingReception:
                return new ConfirmOutcome(invocation.Id, invocation.Status.ToString());
            case InvocationStatus.Proposed when invocation.ExpiresAt <= now:
                invocation.Expire(now);
                await db.SaveChangesAsync(cancellationToken);
                return ConciergeErrors.ProposalExpired;
            case InvocationStatus.Proposed:
                break;
            case InvocationStatus.Expired:
                return ConciergeErrors.ProposalExpired;
            default:
                return ConciergeErrors.ProposalClosed;
        }

        // A5 (owner, 2026-12-27): the stay's chat orders today, this one included, above the property's limit → reception decides.
        var approval = invocation.Tool == ToolNames.RoomService && await AboveDailyLimitAsync(invocation, now, cancellationToken);
        if (approval)
        {
            invocation.AwaitReception(now);
            var conversation = await db.Conversations.SingleAsync(row => row.Id == invocation.ConversationId, cancellationToken);
            var text = ConciergeTexts.Get(ConciergeTexts.OrderToReception, conversation.Language);
            db.Messages.Add(ChatMessage.FromAssistant(conversation, MessageKind.Text, text, text, conversation.Language, null, false, 0, 0, now));
        }
        else
        {
            invocation.Confirm(now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (approval)
            {
                using var details = JsonDocument.Parse(invocation.Details!);
                var room = details.RootElement.TryGetProperty("room", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                var currency = details.RootElement.GetProperty("currency").GetString()!;
                await publisher.PublishAsync(new OrderApprovalRequested(invocation.Id, invocation.StayId, room, RoomServiceTool.TotalOf(invocation), currency), cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            // Two taps at the same moment: the other one confirmed it; both go on to step 2, which runs once.
            return new ConfirmOutcome(invocation.Id, nameof(InvocationStatus.Confirmed));
        }

        return new ConfirmOutcome(invocation.Id, invocation.Status.ToString());
    }

    private async Task<bool> AboveDailyLimitAsync(ToolInvocation invocation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var settings = await db.Settings.AsNoTracking().SingleOrDefaultAsync(row => row.PropertyId == invocation.PropertyId, cancellationToken)
            ?? ConciergeSettings.Defaults(invocation.TenantId, invocation.PropertyId);
        var zone = (await setup.GetSettingsAsync(invocation.PropertyId, cancellationToken))?.TimeZoneId;
        var dayStart = LoadChatContextHandler.LocalDayStart(now, zone);
        var earlier = await db.Invocations.AsNoTracking()
            .Where(row => row.ConversationId == invocation.ConversationId && row.Id != invocation.Id && row.Tool == ToolNames.RoomService && row.DecidedAt >= dayStart
                && (row.Status == InvocationStatus.Executed || row.Status == InvocationStatus.Confirmed || row.Status == InvocationStatus.AwaitingReception))
            .ToListAsync(cancellationToken);
        return earlier.Sum(RoomServiceTool.TotalOf) + RoomServiceTool.TotalOf(invocation) > settings.ChatOrderDailyLimit;
    }
}

/// <summary>The guest dismisses a proposal (or one that waits for reception). Nothing was done, nothing will be.</summary>
internal sealed record CancelProposal(Guid InvocationId) : ICommand<Result>;

internal sealed class CancelProposalHandler(ConciergeDbContext db, ICurrentGuest guest, IClock clock) : ICommandHandler<CancelProposal, Result>
{
    public async Task<Result> HandleAsync(CancelProposal request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invocation = await db.Invocations.SingleOrDefaultAsync(row => row.Id == request.InvocationId && row.StayId == guest.StayId && row.Details != null, cancellationToken);
        if (invocation is null)
        {
            return ConciergeErrors.InvocationNotFound;
        }

        if (invocation.Status == InvocationStatus.Cancelled)
        {
            return Result.Success();
        }

        if (!invocation.Cancel(clock.UtcNow))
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

        return Result.Success();
    }
}

/// <summary>A confirmed invocation as step 2 needs it (read-only copy).</summary>
internal sealed record GetConfirmedInvocation(Guid InvocationId) : IQuery<Result<ToolInvocation>>;

internal sealed class GetConfirmedInvocationHandler(ConciergeDbContext db) : IQueryHandler<GetConfirmedInvocation, Result<ToolInvocation>>
{
    public async Task<Result<ToolInvocation>> HandleAsync(GetConfirmedInvocation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invocation = await db.Invocations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.InvocationId, cancellationToken);
        return invocation is null ? ConciergeErrors.InvocationNotFound : invocation;
    }
}

/// <summary>Step 3 — the outcome, once: only a still confirmed invocation is closed; the guest reads the outcome in the chat.</summary>
internal sealed record RecordExecution(Guid InvocationId, string? Result, string? FailureCode, string Reply) : ICommand<Result>;

internal sealed class RecordExecutionHandler(ConciergeDbContext db, IIntegrationEventPublisher publisher, HospitalityOS.BuildingBlocks.Realtime.IRealtimeNotifier notifier, IClock clock) : ICommandHandler<RecordExecution, Result>
{
    public async Task<Result> HandleAsync(RecordExecution request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invocation = await db.Invocations.SingleOrDefaultAsync(row => row.Id == request.InvocationId, cancellationToken);
        if (invocation is null || invocation.Status != InvocationStatus.Confirmed)
        {
            return Result.Success();
        }

        var conversation = await db.Conversations.SingleAsync(row => row.Id == invocation.ConversationId, cancellationToken);
        var now = clock.UtcNow;
        if (request.Result is { } result)
        {
            invocation.Executed(result, now);
        }
        else
        {
            invocation.Failed(request.FailureCode ?? "concierge.failed", now);
        }

        conversation.Touch(conversation.Language, now);
        db.Messages.Add(ChatMessage.FromAssistant(conversation, MessageKind.Text, request.Reply, request.Reply, conversation.Language, null, false, 0, 0, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await publisher.PublishAsync(new ToolExecuted(invocation.Id, invocation.StayId, conversation.RoomNumber, invocation.Tool, invocation.Status.ToString()), cancellationToken);
            await notifier.NotifyStayAsync(invocation.StayId, new HospitalityOS.BuildingBlocks.Realtime.RealtimeMessage(Contracts.ConciergeMessageTypes.ChatChanged, new { }), cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another confirm recorded it first: one outcome, one message.
            return Result.Success();
        }

        return Result.Success();
    }
}

/// <summary>
/// The guest's Confirm (A3, A4): step 1, then the tool in its own scope under the invocation's idempotency key, then the
/// outcome. A confirm of something already done runs step 2 again — the module replays its stored result — and step 3
/// changes nothing, so the answer is the same and nothing happens twice.
/// </summary>
internal sealed partial class ConciergeConfirmations(
    IDispatcher dispatcher,
    IServiceScopeFactory scopes,
    ITenantContext tenant,
    ICurrentGuest guest,
    ICorrelationContext correlation,
    ILogger<ConciergeConfirmations> logger)
{
    /// <summary>The module's answer while the same key is still being executed (another tap, a moment earlier).</summary>
    public const string InProgressCode = "idempotency.request_in_progress";

    public async Task<Result<ConversationResponse>> ConfirmAsync(Guid invocationId, CancellationToken cancellationToken)
    {
        var decided = await dispatcher.SendAsync(new ConfirmProposal(invocationId), cancellationToken);
        if (decided.IsFailure)
        {
            return decided.Error;
        }

        if (decided.Value.Status == nameof(InvocationStatus.Confirmed) && guest.StayId is { } stayId)
        {
            await ExecuteAsync(invocationId, stayId, cancellationToken);
        }

        return await dispatcher.QueryAsync(new GetMyConversation(), cancellationToken);
    }

    /// <summary>Reception's approval of a chat order above the daily limit (A5): then steps 2 and 3 as after a guest's confirmation.</summary>
    public async Task<Result> ApproveAsync(Guid invocationId, CancellationToken cancellationToken)
    {
        var approved = await dispatcher.SendAsync(new ApproveChatOrder(invocationId), cancellationToken);
        if (approved.IsFailure)
        {
            return approved.Error;
        }

        await ExecuteAsync(invocationId, approved.Value, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<ConversationResponse>> CancelAsync(Guid invocationId, CancellationToken cancellationToken)
    {
        var cancelled = await dispatcher.SendAsync(new CancelProposal(invocationId), cancellationToken);
        return cancelled.IsFailure ? cancelled.Error : await dispatcher.QueryAsync(new GetMyConversation(), cancellationToken);
    }

    /// <summary>Steps 2 and 3 for a confirmed invocation of <paramref name="stayId"/> (also reception's approval, A5).</summary>
    public async Task ExecuteAsync(Guid invocationId, Guid stayId, CancellationToken cancellationToken)
    {
        var invocation = await dispatcher.QueryAsync(new GetConfirmedInvocation(invocationId), cancellationToken);
        var context = await dispatcher.QueryAsync(new LoadChatContext(stayId), cancellationToken);
        if (invocation.IsFailure || invocation.Value.Status != InvocationStatus.Confirmed)
        {
            return;
        }

        var language = context.IsSuccess && context.Value.Conversation is { } conversation ? conversation.Language : "en";
        if (context.IsFailure)
        {
            // The stay left the house between proposal and confirmation: nothing may be done for it any more.
            await dispatcher.SendAsync(new RecordExecution(invocationId, null, context.Error.Code, ConciergeTexts.Get(ConciergeTexts.ActionFailed, language)), cancellationToken);
            return;
        }

        var session = SessionFor(invocation.Value, context.Value, language);
        var executed = await RunInOwnScopeAsync(invocation.Value, session, cancellationToken);
        if (executed.IsFailure && executed.Error.Code == InProgressCode)
        {
            return; // the other tap is executing it right now and records the outcome
        }

        var reply = executed.IsSuccess ? Reply(invocation.Value.Tool, executed.Value.Result, language) : ConciergeTexts.Get(FailureText(executed.Error.Code), language);
        if (executed.IsFailure)
        {
            LogExecutionFailed(logger, invocation.Value.Tool, executed.Error.Code);
        }

        await dispatcher.SendAsync(new RecordExecution(invocationId, executed.IsSuccess ? executed.Value.Result : null, executed.IsFailure ? executed.Error.Code : null, reply), cancellationToken);
    }

    private static ToolSession SessionFor(ToolInvocation invocation, ChatContext context, string language) => new(
        invocation.TenantId, invocation.PropertyId, invocation.StayId, context.RoomId, context.RoomNumber, invocation.ConversationId, language, context.StaffLanguage,
        context.Currency, context.TimeZoneId, context.RecentGuestTexts)
    { RedactionTerms = context.RedactionTerms };

    /// <summary>A4: the module's command runs in a fresh scope whose idempotency key is the invocation's.</summary>
    private async Task<Result<ToolExecution>> RunInOwnScopeAsync(ToolInvocation invocation, ToolSession session, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<TenantContext>().Set(tenant.RequireTenantId(), tenant.PropertyId);
        if (correlation.CorrelationId is { } correlationId)
        {
            services.GetRequiredService<CorrelationContext>().Set(correlationId);
        }

        services.GetRequiredService<IdempotencyKey>().Set(invocation.IdempotencyKey);
        if (services.GetRequiredService<ToolRegistry>().Find(invocation.Tool) is not IActionConciergeTool tool)
        {
            return ToolErrors.UnknownTool;
        }

        return await tool.ExecuteAsync(invocation, session, cancellationToken);
    }

    /// <summary>The outcome in the guest's words (ConciergeTexts), from the module's result.</summary>
    internal static string Reply(string tool, string result, string language)
    {
        using var document = JsonDocument.Parse(result);
        var root = document.RootElement;
        return tool switch
        {
            ToolNames.RoomService => ConciergeTexts.Get(
                ConciergeTexts.OrderPlaced, language, root.GetProperty("total").GetString()!, root.GetProperty("currency").GetString()!,
                root.GetProperty("acceptWithinMinutes").GetInt32().ToString(CultureInfo.InvariantCulture)),
            ToolNames.Privacy => ConciergeTexts.Get(ConciergeTexts.PrivacySet, language),
            ToolNames.LateCheckOut => ConciergeTexts.Get(ConciergeTexts.LateCheckOutSent, language),
            ToolNames.Handover => ConciergeTexts.Get(ConciergeTexts.HandoverSent, language),
            _ => ConciergeTexts.Get(ConciergeTexts.RequestSent, language),
        };
    }

    private static string FailureText(string code) => code switch
    {
        "dining.item_unavailable" or "dining.sold_out" or "dining.mixed_outlets" => ConciergeTexts.NotOnMenu,
        "guest-services.too_many_requests" => ConciergeTexts.ToolLimit,
        _ => ConciergeTexts.ActionFailed,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Concierge tool {Tool} failed after the guest's confirmation ({Code})")]
    private static partial void LogExecutionFailed(ILogger logger, string tool, string code);
}

/// <summary>
/// A7: proposals nobody answered within 10 minutes are marked <c>Expired</c> in the log (property job, every minute); the
/// guest app already shows them expired from the first second after.
/// </summary>
internal sealed record ExpireProposals : ICommand<Result>
{
    public const string JobName = "concierge.proposal-expiry";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
}

internal sealed class ExpireProposalsHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<ExpireProposals, Result>
{
    public async Task<Result> HandleAsync(ExpireProposals request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var now = clock.UtcNow;
        await db.Invocations
            .Where(row => row.PropertyId == propertyId && row.Status == InvocationStatus.Proposed && row.ExpiresAt <= now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, InvocationStatus.Expired).SetProperty(row => row.DecidedAt, now), cancellationToken);
        return Result.Success();
    }
}
