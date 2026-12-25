using HospitalityOS.BuildingBlocks.Api;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Modules.Dining.Features;

internal sealed record OutletBody(string Code, Dictionary<string, string> Name, int? AcceptTimeoutMinutes);

internal sealed record SectionBody(Dictionary<string, string> Name, int SortOrder);

internal sealed record MenuItemBody(Guid SectionId, Dictionary<string, string> Name, Dictionary<string, string>? Description, MoneyDto Price, List<string>? Allergens, string? Station, Guid? StockItemId, int SortOrder);

internal sealed record AvailabilityBody(bool Available);

internal sealed record StockItemBody(string Name, string Unit, int Quantity, int LowThreshold);

internal sealed record StockAdjustmentBody(int Delta);

/// <summary>The body of a guest's order: items and quantities. Prices or totals the client adds are not part of it (D5).</summary>
internal sealed record PlaceOrderBody(Guid OutletId, List<OrderLineRequest> Lines, string? Notes, string? Language);

/// <summary>Endpoints of Dining: staff under <c>/api/dining</c>, the guest's under <c>/api/guest/dining</c>.</summary>
internal static class DiningEndpoints
{
    public static void MapStaff(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/dining").WithTags("Dining");

        group.MapGet("/menu", async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetMenu(), cancellationToken)).ToHttpResult())
            .WithName("GetDiningMenu")
            .RequirePermission(Permissions.Orders.View);

        group.MapPost(
                "/outlets",
                async (OutletBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CreateOutlet(body.Code, body.Name, body.AcceptTimeoutMinutes), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/dining/outlets/{created.Id}", created)))
            .WithName("CreateDiningOutlet")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Menu.Manage);

        group.MapPost(
                "/outlets/{id:guid}/sections",
                async (Guid id, SectionBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CreateMenuSection(id, body.Name, body.SortOrder), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/dining/sections/{created.Id}", created)))
            .WithName("CreateMenuSection")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Menu.Manage);

        group.MapPost(
                "/menu-items",
                async (MenuItemBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(
                        new CreateMenuItem(body.SectionId, body.Name, body.Description, body.Price, body.Allergens, body.Station, body.StockItemId, body.SortOrder), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/dining/menu-items/{created.Id}", created)))
            .WithName("CreateMenuItem")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Menu.Manage);

        group.MapPut(
                "/menu-items/{id:guid}/availability",
                async (Guid id, AvailabilityBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetItemAvailability(id, body.Available), cancellationToken)).ToHttpResult())
            .WithName("SetMenuItemAvailability")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Menu.Manage);

        group.MapGet("/stock-items", async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListStockItems(), cancellationToken)).ToHttpResult())
            .WithName("ListStockItems")
            .RequirePermission(Permissions.Stock.Manage);

        group.MapPost(
                "/stock-items",
                async (StockItemBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CreateStockItem(body.Name, body.Unit, body.Quantity, body.LowThreshold), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/dining/stock-items/{created.Id}", created)))
            .WithName("CreateStockItem")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Stock.Manage);

        group.MapPost(
                "/stock-items/{id:guid}/adjustments",
                async (Guid id, StockAdjustmentBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new AdjustStock(id, body.Delta), cancellationToken)).ToHttpResult())
            .WithName("AdjustStock")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Stock.Manage);

        group.MapGet(
                "/orders",
                async (bool? open, Guid? stayId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListOrders(open ?? false, stayId), cancellationToken)).ToHttpResult())
            .WithName("ListDiningOrders")
            .RequirePermission(Permissions.Orders.View);

        MapStep(group, "acceptance", OrderStep.Accept, "AcceptDiningOrder");
        MapStep(group, "rejection", OrderStep.Reject, "RejectDiningOrder");
        MapStep(group, "cancellation", OrderStep.Cancel, "CancelDiningOrder");
        MapStep(group, "pickup", OrderStep.PickUp, "PickUpDiningOrder");
        MapStep(group, "delivery", OrderStep.Deliver, "DeliverDiningOrder");

        group.MapPost(
                "/orders/{id:guid}/delivered-cancellation",
                async (Guid id, CancelDeliveredOrderBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CancelDeliveredOrder(id, body.Reason), cancellationToken)).ToHttpResult())
            .WithName("CancelDeliveredDiningOrder")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Orders.CancelDelivered);

        MapTicket(group, "start", false, "StartKitchenTicket");
        MapTicket(group, "ready", true, "CompleteKitchenTicket");

        group.MapGet("/losses", async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListLosses(), cancellationToken)).ToHttpResult())
            .WithName("ListDiningLosses")
            .RequirePermission(Permissions.Menu.Manage);
    }

    /// <summary>The guest app: <c>/api/guest/dining</c>, the stay and room from the token only. Never cached.</summary>
    public static void MapGuest(IEndpointRouteBuilder endpoints)
    {
        var guest = endpoints.MapGroup("/api/guest/dining").WithTags("Guest");

        guest.MapGet(
                "/menu",
                async (string? language, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetMyMenu(language), cancellationToken)).ToHttpResult();
                })
            .WithName("GetMyMenu")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.OrdersCreate);

        guest.MapGet(
                "/orders",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new ListMyOrders(), cancellationToken)).ToHttpResult();
                })
            .WithName("ListMyOrders")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.OrdersCreate);

        guest.MapPost(
                "/orders",
                async (PlaceOrderBody body, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.SendAsync(new PlaceMyOrder(body.OutletId, body.Lines ?? [], body.Notes, body.Language), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/guest/dining/orders/{created.Id}", created));
                })
            .WithName("PlaceMyOrder")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequireGuestCapability(GuestCapabilities.OrdersCreate);

        guest.MapPost(
                "/orders/{id:guid}/cancellation",
                async (Guid id, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.SendAsync(new CancelMyOrder(id), cancellationToken)).ToHttpResult();
                })
            .WithName("CancelMyOrder")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequireGuestCapability(GuestCapabilities.OrdersCreate);
    }

    private static void MapStep(RouteGroupBuilder group, string path, OrderStep step, string name) =>
        group.MapPost(
                $"/orders/{{id:guid}}/{path}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ChangeOrder(id, step), cancellationToken)).ToHttpResult())
            .WithName(name)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(StepPermissions.For(step));

    private static void MapTicket(RouteGroupBuilder group, string path, bool ready, string name) =>
        group.MapPost(
                $"/tickets/{{id:guid}}/{path}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ChangeTicket(id, ready), cancellationToken)).ToHttpResult())
            .WithName(name)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Orders.Prepare);

    private static void NoStore(HttpContext http) => http.Response.Headers.CacheControl = "no-store";
}
