using System.Globalization;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Modules.GuestServices.Features;

internal sealed record CreateServiceRequestBody(string Category, string? Description, Guid? RoomId, Guid? ReservationId, TimeOnly? RequestedTime, string? Priority);

internal sealed record SetServiceRequestPriorityBody(string Priority);

internal sealed record CreateMyRequestBody(string Category, string? Description, string? Language);

internal sealed record PrivacyBody(string State);

/// <summary>Endpoints of GuestServices: the staff queue and settings under <c>/api/guest-services</c>, the guest's under <c>/api/guest</c>.</summary>
internal static class GuestServicesEndpoints
{
    public static void MapStaff(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/guest-services").WithTags("Guest services");
        var requests = group.MapGroup("/requests");

        requests.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListServiceRequests(), cancellationToken)).ToHttpResult())
            .WithName("ListServiceRequests")
            .RequirePermission(Permissions.Requests.Manage);

        requests.MapPost(
                string.Empty,
                async (CreateServiceRequestBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(
                        new CreateServiceRequest(body.Category, body.Description, body.RoomId, body.ReservationId, body.RequestedTime, body.Priority),
                        cancellationToken)).ToHttpResult(created => TypedResults.Created($"/api/guest-services/requests/{created.Id}", created)))
            .WithName("CreateServiceRequest")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Requests.Create);

        requests.MapPut(
                "/{id:guid}/priority",
                async (Guid id, SetServiceRequestPriorityBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetServiceRequestPriority(id, body.Priority), cancellationToken)).ToHttpResult())
            .WithName("SetServiceRequestPriority")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Requests.Manage);

        MapAction(requests, "start", RequestAction.Start, "StartServiceRequest");
        MapAction(requests, "completion", RequestAction.Complete, "CompleteServiceRequest");
        MapAction(requests, "cancellation", RequestAction.Cancel, "CancelServiceRequest");
        MapAction(requests, "reopening", RequestAction.Reopen, "ReopenServiceRequest");

        var privacy = group.MapGroup("/room-privacy");
        privacy.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListRoomPrivacy(), cancellationToken)).ToHttpResult())
            .WithName("ListRoomPrivacy")
            .RequirePermission(Permissions.Requests.Manage);

        privacy.MapPut(
                "/{roomId:guid}",
                async (Guid roomId, PrivacyBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetRoomPrivacy(roomId, body.State), cancellationToken)).ToHttpResult())
            .WithName("SetRoomPrivacy")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Requests.Manage);

        var policies = group.MapGroup("/category-policies");
        policies.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListCategoryPolicies(), cancellationToken)).ToHttpResult())
            .WithName("ListCategoryPolicies")
            .RequirePermission(Permissions.Sla.View);

        // The category is not a resource id, so it travels in the body (like 3.7's consent type).
        policies.MapPut(
                string.Empty,
                async (CategoryPolicyBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetCategoryPolicy(body.Category, body.Department, body.TargetMinutes, body.Level2AfterMinutes), cancellationToken)).ToHttpResult())
            .WithName("SetCategoryPolicy")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Sla.PoliciesManage);
    }

    /// <summary>The guest app: <c>/api/guest/requests</c> and <c>/api/guest/privacy</c>, the stay from the token only. Never cached.</summary>
    public static void MapGuest(IEndpointRouteBuilder endpoints)
    {
        var guest = endpoints.MapGroup("/api/guest").WithTags("Guest");

        guest.MapGet(
                "/requests",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new ListMyRequests(), cancellationToken)).ToHttpResult();
                })
            .WithName("ListMyRequests")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.RequestsView);

        guest.MapPost(
                "/requests",
                async Task<Results<Created<GuestRequestResponse>, ProblemHttpResult>> (CreateMyRequestBody body, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    var result = await dispatcher.SendAsync(new CreateMyRequest(body.Category, body.Description, body.Language), cancellationToken);
                    if (result.IsFailure)
                    {
                        return result.Error.ToProblem();
                    }

                    if (result.Value.RetryAfter is { } wait)
                    {
                        return TooManyRequests(http, wait);
                    }

                    return TypedResults.Created($"/api/guest/requests/{result.Value.Request!.Id}", result.Value.Request);
                })
            .WithName("CreateMyRequest")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireGuestCapability(GuestCapabilities.RequestsCreate);

        guest.MapGet(
                "/privacy",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetMyPrivacy(), cancellationToken)).ToHttpResult();
                })
            .WithName("GetMyPrivacy")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.PrivacySet);

        guest.MapPut(
                "/privacy",
                async (PrivacyBody body, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.SendAsync(new SetMyPrivacy(body.State), cancellationToken)).ToHttpResult();
                })
            .WithName("SetMyPrivacy")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.PrivacySet);
    }

    private static void MapAction(RouteGroupBuilder requests, string path, RequestAction action, string name) =>
        requests.MapPost(
                $"/{{id:guid}}/{path}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ChangeServiceRequest(id, action), cancellationToken)).ToHttpResult())
            .WithName(name)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Requests.Manage);

    /// <summary>The per-stay limit: 429 with <c>Retry-After</c> and a code the guest app turns into its own friendly text.</summary>
    private static ProblemHttpResult TooManyRequests(HttpContext http, TimeSpan wait)
    {
        var seconds = (int)Math.Ceiling(wait.TotalSeconds);
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Detail = "You have sent several requests in a short time. Please wait a few minutes or contact reception.",
        };
        problem.Extensions[ErrorHttpMapping.CodeExtension] = GuestServicesErrors.TooManyRequestsCode;
        problem.Extensions["retryAfterSeconds"] = seconds;
        return TypedResults.Problem(problem);
    }

    private static void NoStore(HttpContext http) => http.Response.Headers.CacheControl = "no-store";
}
