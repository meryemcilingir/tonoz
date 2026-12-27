using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Modules.Concierge.Features;

internal sealed record ChatMessageBody(string? Text, string? Language);

internal sealed record KnowledgeEntryBody(string Language, string Title, string Body, bool IsActive, uint? Version);

internal sealed record ConciergeSettingsBody(bool Enabled, IReadOnlyList<string>? DisabledTools, int MessagesPerDay, int ToolCallsPerHour, decimal ChatOrderDailyLimit, string EmergencyNumber, uint? Version);

/// <summary>The guest's chat under <c>/api/guest/concierge</c> (the stay from the token only, never cached) and the staff's settings under <c>/api/concierge</c>.</summary>
internal static class ConciergeEndpoints
{
    public static void MapGuest(IEndpointRouteBuilder endpoints)
    {
        var chat = endpoints.MapGroup("/api/guest/concierge").WithTags("Guest");

        chat.MapGet(
                string.Empty,
                async (ConciergeTurns turns, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await turns.ViewAsync(cancellationToken)).ToHttpResult();
                })
            .WithName("GetMyConversation")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.ConciergeChat);

        chat.MapPost(
                "/messages",
                async (ChatMessageBody body, ConciergeTurns turns, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await turns.SendAsync(body.Text, body.Language, cancellationToken)).ToHttpResult();
                })
            .WithName("SendConciergeMessage")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequireGuestCapability(GuestCapabilities.ConciergeChat);

        // A3/A4 (task 4.2): only this tap executes a proposal — Idempotency-Key required (E5).
        chat.MapPost(
                "/tool-invocations/{id:guid}/confirmation",
                async (Guid id, ConciergeConfirmations confirmations, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await confirmations.ConfirmAsync(id, cancellationToken)).ToHttpResult();
                })
            .WithName("ConfirmConciergeProposal")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequireGuestCapability(GuestCapabilities.ConciergeChat);

        chat.MapPost(
                "/tool-invocations/{id:guid}/cancellation",
                async (Guid id, ConciergeConfirmations confirmations, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await confirmations.CancelAsync(id, cancellationToken)).ToHttpResult();
                })
            .WithName("CancelConciergeProposal")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequireGuestCapability(GuestCapabilities.ConciergeChat);
    }

    public static void MapStaff(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/concierge").WithTags("Concierge");
        var knowledge = group.MapGroup("/knowledge");

        knowledge.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListKnowledgeEntries(), cancellationToken)).ToHttpResult())
            .WithName("ListKnowledgeEntries")
            .RequirePermission(Permissions.Concierge.Configure);

        knowledge.MapPost(
                string.Empty,
                async (KnowledgeEntryBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SaveKnowledgeEntry(null, body.Language, body.Title, body.Body, body.IsActive, null), cancellationToken))
                    .ToHttpResult(created => TypedResults.Created($"/api/concierge/knowledge/{created.Id}", created)))
            .WithName("CreateKnowledgeEntry")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Concierge.Configure);

        knowledge.MapPut(
                "/{id:guid}",
                async (Guid id, KnowledgeEntryBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SaveKnowledgeEntry(id, body.Language, body.Title, body.Body, body.IsActive, body.Version), cancellationToken)).ToHttpResult())
            .WithName("UpdateKnowledgeEntry")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Concierge.Configure);

        knowledge.MapDelete(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new DeleteKnowledgeEntry(id), cancellationToken)).ToHttpResult())
            .WithName("DeleteKnowledgeEntry")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Concierge.Configure);

        // A7 (task 4.6): the manager log — redacted conversations, every tool call, limits, tokens, the provider's time.
        var log = group.MapGroup("/log");
        log.MapGet(
                "/conversations",
                async (DateOnly? from, DateOnly? to, string? outcome, int? page, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListConciergeConversations(from, to, outcome, page ?? 0), cancellationToken)).ToHttpResult())
            .WithName("ListConciergeConversations")
            .RequirePermission(Permissions.Concierge.LogsView);

        log.MapGet(
                "/conversations/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetConciergeConversation(id), cancellationToken)).ToHttpResult())
            .WithName("GetConciergeConversation")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Concierge.LogsView);

        log.MapGet(
                "/metrics",
                async (int? days, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetConciergeMetrics(days ?? 7), cancellationToken)).ToHttpResult())
            .WithName("GetConciergeMetrics")
            .RequirePermission(Permissions.Concierge.LogsView);

        // A5 (task 4.3): chat orders above the daily limit, for whoever may charge a room.
        var approvals = group.MapGroup("/approvals");
        approvals.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListOrderApprovals(), cancellationToken)).ToHttpResult())
            .WithName("ListConciergeOrderApprovals")
            .RequirePermission(Permissions.Folio.PostCharge);

        approvals.MapPost(
                "/{id:guid}/approval",
                async (Guid id, ConciergeConfirmations confirmations, CancellationToken cancellationToken) => (await confirmations.ApproveAsync(id, cancellationToken)).ToHttpResult())
            .WithName("ApproveConciergeOrder")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Folio.PostCharge);

        approvals.MapPost(
                "/{id:guid}/rejection",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new DeclineChatOrder(id), cancellationToken)).ToHttpResult())
            .WithName("DeclineConciergeOrder")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Folio.PostCharge);

        group.MapGet(
                "/settings",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetConciergeSettings(), cancellationToken)).ToHttpResult())
            .WithName("GetConciergeSettings")
            .RequirePermission(Permissions.Concierge.Configure);

        group.MapPut(
                "/settings",
                async (ConciergeSettingsBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(
                        new SetConciergeSettings(body.Enabled, body.DisabledTools ?? [], body.MessagesPerDay, body.ToolCallsPerHour, body.ChatOrderDailyLimit, body.EmergencyNumber, body.Version),
                        cancellationToken)).ToHttpResult())
            .WithName("SetConciergeSettings")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Concierge.Configure);
    }

    private static void NoStore(HttpContext http) => http.Response.Headers.CacheControl = "no-store";
}
