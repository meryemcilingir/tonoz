using FluentValidation;
using HospitalityOS.BuildingBlocks.Api;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Infrastructure;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.Guests.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Features;

internal sealed record OrderLineResponse(Guid MenuItemId, string Name, MoneyDto UnitPrice, int Quantity, string? Notes, string Station, IReadOnlyList<string> Allergens);

internal sealed record AllergyResponse(string? Allergen, string Text);

/// <summary>The allergy panel of a ticket and the runner's view: every food allergy in full, and dietary needs. Never a name.</summary>
internal sealed record AllergyPanelResponse(IReadOnlyList<AllergyResponse> Allergies, IReadOnlyList<string> Dietary);

internal sealed record TicketResponse(Guid Id, string Station, string Status, DateTimeOffset? StartedAt, DateTimeOffset? ReadyAt);

/// <summary>
/// An order as the kitchen display, the runner list and the front desk see it: the room number, the lines, the allergies —
/// and nothing that names the guest (ADR-0027 §2).
/// </summary>
internal sealed record OrderResponse(
    Guid Id,
    Guid OutletId,
    string? RoomNumber,
    Guid? StayId,
    string Status,
    string Channel,
    MoneyDto Total,
    DateOnly BusinessDate,
    string? Notes,
    AllergyPanelResponse? Allergies,
    IReadOnlyList<OrderLineResponse> Lines,
    IReadOnlyList<TicketResponse> Tickets,
    DateTimeOffset PlacedAt,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? PickedUpAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? ClosedAt,
    string? EndReason,
    bool UnbilledLoss,
    DateTimeOffset AcceptBy);

/// <summary>An order as its guest sees it.</summary>
internal sealed record GuestOrderResponse(
    Guid Id,
    string Status,
    MoneyDto Total,
    IReadOnlyList<OrderLineResponse> Lines,
    DateTimeOffset PlacedAt,
    DateTimeOffset? DeliveredAt,
    string? EndReason,
    bool CanCancel);

internal sealed class OrderViews(DiningDbContext db)
{
    public async Task<IReadOnlyList<OrderResponse>> ForStaffAsync(IReadOnlyList<Order> orders, CancellationToken cancellationToken)
    {
        var ids = orders.Select(order => order.Id).ToList();
        var lines = (await db.Lines.AsNoTracking().Where(line => ids.Contains(line.OrderId)).OrderBy(line => line.LineNumber).ToListAsync(cancellationToken)).ToLookup(line => line.OrderId);
        var tickets = (await db.Tickets.AsNoTracking().Where(ticket => ids.Contains(ticket.OrderId)).OrderBy(ticket => ticket.Station).ToListAsync(cancellationToken)).ToLookup(ticket => ticket.OrderId);
        var outlets = await db.Outlets.AsNoTracking().ToDictionaryAsync(outlet => outlet.Id, outlet => outlet.AcceptTimeoutMinutes, cancellationToken);
        return [.. orders.Select(order => ForStaff(order, lines[order.Id], tickets[order.Id], outlets.GetValueOrDefault(order.OutletId, Outlet.DefaultAcceptTimeoutMinutes)))];
    }

    public async Task<OrderResponse> ForStaffAsync(Order order, CancellationToken cancellationToken) => (await ForStaffAsync([order], cancellationToken))[0];

    public async Task<IReadOnlyList<GuestOrderResponse>> ForGuestAsync(IReadOnlyList<Order> orders, CancellationToken cancellationToken)
    {
        var ids = orders.Select(order => order.Id).ToList();
        var lines = (await db.Lines.AsNoTracking().Where(line => ids.Contains(line.OrderId)).OrderBy(line => line.LineNumber).ToListAsync(cancellationToken)).ToLookup(line => line.OrderId);
        return [.. orders.Select(order => new GuestOrderResponse(
            order.Id, order.Status.ToString(), MoneyDto.From(order.Total), [.. lines[order.Id].Select(Line)], order.PlacedAt, order.DeliveredAt,
            order.EndReason?.ToString(), order.Status == OrderStatus.Placed))];
    }

    private static OrderResponse ForStaff(Order order, IEnumerable<OrderLine> lines, IEnumerable<KitchenTicket> tickets, int acceptTimeoutMinutes)
    {
        var snapshot = AllergySnapshots.Read(order.AllergySnapshot);
        return new OrderResponse(
            order.Id, order.OutletId, order.RoomNumber, order.StayId, order.Status.ToString(), order.Channel.ToString(), MoneyDto.From(order.Total), order.BusinessDate, order.Notes,
            snapshot is null ? null : new AllergyPanelResponse([.. snapshot.Allergies.Select(allergy => new AllergyResponse(allergy.Allergen, allergy.Text))], snapshot.Dietary),
            [.. lines.Select(Line)],
            [.. tickets.Select(ticket => new TicketResponse(ticket.Id, ticket.Station.ToString(), ticket.Status.ToString(), ticket.StartedAt, ticket.ReadyAt))],
            order.PlacedAt, order.AcceptedAt, order.ReadyAt, order.PickedUpAt, order.DeliveredAt, order.ClosedAt, order.EndReason?.ToString(), order.UnbilledLoss,
            order.PlacedAt.AddMinutes(acceptTimeoutMinutes));
    }

    private static OrderLineResponse Line(OrderLine line) =>
        new(line.MenuItemId, line.Name, MoneyDto.From(line.UnitPrice), line.Quantity, line.Notes, line.Station.ToString(), line.Allergens);
}

// ---------- PlaceMyOrder (guest) ----------

internal sealed record OrderLineRequest(Guid MenuItemId, int Quantity, string? Notes);

/// <summary>
/// A room-service order from the guest app (<c>guest.orders.create</c>) for the guest's own stay and room — both from the
/// token, never from the body. The body names items and quantities only: prices and the total come from the menu (D5),
/// whatever else the client sends. In one transaction: D1 (idempotent by <c>Idempotency-Key</c>), D2 (every item
/// available, stock reserved atomically), the allergy snapshot (ADR-0027 §2) and <c>order-placed</c>.
/// </summary>
internal sealed record PlaceMyOrder(Guid OutletId, IReadOnlyList<OrderLineRequest> Lines, string? Notes, string? Language) : ICommand<Result<GuestOrderResponse>>, IIdempotentCommand
{
    public const int MaxLines = 20;
    public const int MaxQuantity = 20;
}

internal sealed class PlaceMyOrderValidator : AbstractValidator<PlaceMyOrder>
{
    public PlaceMyOrderValidator()
    {
        RuleFor(request => request.Lines).NotEmpty().Must(lines => lines is null || lines.Count <= PlaceMyOrder.MaxLines).WithMessage($"Up to {PlaceMyOrder.MaxLines} lines.");
        RuleForEach(request => request.Lines).ChildRules(line =>
        {
            line.RuleFor(value => value.Quantity).InclusiveBetween(1, PlaceMyOrder.MaxQuantity);
            line.RuleFor(value => value.Notes).MaximumLength(OrderLine.NotesMaxLength);
        });
        RuleFor(request => request.Notes).MaximumLength(Order.NotesMaxLength);
        RuleFor(request => request.Language).MaximumLength(8);
    }
}

internal sealed class PlaceMyOrderHandler(ITenantContext tenant, ICurrentGuest guest, OrderPlacement placement, OrderViews views)
    : ICommandHandler<PlaceMyOrder, Result<GuestOrderResponse>>
{
    public async Task<Result<GuestOrderResponse>> HandleAsync(PlaceMyOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || guest.StayId is not { } stayId)
        {
            return DiningErrors.StayNotInHouse;
        }

        var placed = await placement.PlaceAsync(propertyId, stayId, request.OutletId, request.Lines, request.Notes, request.Language, OrderChannel.GuestApp, cancellationToken);
        return placed.IsFailure ? placed.Error : (await views.ForGuestAsync([placed.Value], cancellationToken))[0];
    }
}

/// <summary>
/// Places a room-service order for an in-house stay (task 3.4; shared by the guest app and, since task 4.2, the concierge):
/// D2 (every item available on the outlet, stock reserved atomically), D5 (prices from the menu), the allergy snapshot
/// (ADR-0027 §2) and <c>order-placed</c>, in the caller's unit of work. D1 is the caller's idempotent command.
/// </summary>
internal sealed class OrderPlacement(
    DiningDbContext db,
    ITenantContext tenant,
    IFrontDeskApi frontDesk,
    IPropertySetupApi setup,
    IGuestsApi guests,
    StockLedger stock,
    DiningDates dates,
    OrderHints hints,
    IIntegrationEventPublisher publisher,
    IClock clock)
{
    public async Task<Result<Order>> PlaceAsync(
        PropertyId propertyId, Guid stayId, Guid outletId, IReadOnlyList<OrderLineRequest> lines, string? notes, string? requestedLanguage, OrderChannel channel, CancellationToken cancellationToken)
    {
        // B5: in house now (the capability check asked before this unit of work; asked again here for the room).
        if (await frontDesk.GetInHouseStayAsync(stayId, cancellationToken) is not { } stay)
        {
            return DiningErrors.StayNotInHouse;
        }

        var outlet = await db.Outlets.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == outletId && candidate.PropertyId == propertyId && candidate.IsActive, cancellationToken);
        if (outlet is null)
        {
            return DiningErrors.OutletNotFound;
        }

        var wanted = lines.Select(line => line.MenuItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(item => wanted.Contains(item.Id) && item.OutletId == outlet.Id).ToDictionaryAsync(item => item.Id, cancellationToken);
        if (items.Count != wanted.Count || items.Values.Any(item => !item.IsAvailable))
        {
            return DiningErrors.ItemUnavailable;
        }

        var reserve = lines
            .Where(line => items[line.MenuItemId].StockItemId is not null)
            .GroupBy(line => items[line.MenuItemId].StockItemId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        if (!await stock.ReserveAsync(reserve, cancellationToken))
        {
            // A failed result rolls the unit of work back: the reservations made before the failing item return with it.
            return DiningErrors.SoldOut;
        }

        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency ?? items.Values.First().Price.Currency;
        var total = lines.Aggregate(Money.Zero(currency), (sum, line) => sum + items[line.MenuItemId].Price.Multiply(line.Quantity));
        var language = string.IsNullOrWhiteSpace(requestedLanguage) ? LocalizedText.FallbackLanguage : requestedLanguage;
        var room = (await setup.GetRoomsAsync(propertyId, cancellationToken)).FirstOrDefault(candidate => candidate.Id.Value == stay.RoomId)?.Number;
        var now = clock.UtcNow;
        var order = Order.Place(
            tenant.RequireTenantId(), propertyId, outlet.Id, stayId, stay.RoomId, room, stay.ReservationId, channel, total,
            await dates.TodayAsync(propertyId, cancellationToken), language, notes, AllergySnapshots.From(await guests.GetFoodNeedsAsync(stay.ReservationId, cancellationToken)),
            null, now);
        db.Orders.Add(order);
        var number = 0;
        foreach (var line in lines)
        {
            var item = items[line.MenuItemId];
            db.Lines.Add(OrderLine.Create(order.TenantId, order.Id, ++number, item, LocalizedText.Resolve(item.Name, language), line.Quantity, line.Notes, now));
        }

        foreach (var station in lines.Select(line => items[line.MenuItemId].Station).Distinct())
        {
            db.Tickets.Add(KitchenTicket.Open(order.TenantId, propertyId, order.Id, station, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(new OrderPlaced(order.Id, stayId, stay.RoomId, total.Amount, total.Currency, order.Channel.ToString(), order.BusinessDate), cancellationToken);
        if (reserve.Count > 0)
        {
            await hints.MenuChangedAsync(cancellationToken);
        }

        await hints.ChangedAsync(order, cancellationToken);
        return order;
    }
}

// ---------- ListMyOrders / CancelMyOrder (guest) ----------

internal sealed record ListMyOrders : IQuery<Result<IReadOnlyList<GuestOrderResponse>>>;

internal sealed class ListMyOrdersHandler(DiningDbContext db, ICurrentGuest guest, OrderViews views) : IQueryHandler<ListMyOrders, Result<IReadOnlyList<GuestOrderResponse>>>
{
    public async Task<Result<IReadOnlyList<GuestOrderResponse>>> HandleAsync(ListMyOrders request, CancellationToken cancellationToken)
    {
        if (guest.StayId is not { } stayId)
        {
            return DiningErrors.StayNotInHouse;
        }

        var orders = await db.Orders.AsNoTracking().Where(order => order.StayId == stayId).OrderByDescending(order => order.PlacedAt).Take(50).ToListAsync(cancellationToken);
        return Result.Success(await views.ForGuestAsync(orders, cancellationToken));
    }
}

/// <summary>D4: the guest may cancel until the kitchen accepted (only while <c>Placed</c>); the stock returns.</summary>
internal sealed record CancelMyOrder(Guid OrderId) : ICommand<Result<GuestOrderResponse>>;

internal sealed class CancelMyOrderHandler(DiningDbContext db, ICurrentGuest guest, OrderEnding ending, OrderViews views, IClock clock)
    : ICommandHandler<CancelMyOrder, Result<GuestOrderResponse>>
{
    public async Task<Result<GuestOrderResponse>> HandleAsync(CancelMyOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await db.Orders.SingleOrDefaultAsync(candidate => candidate.Id == request.OrderId, cancellationToken);
        if (order is null || guest.StayId is not { } stayId || order.StayId != stayId)
        {
            return DiningErrors.OrderNotFound;
        }

        if (!await ending.CancelAsync(order, OrderEndReason.Guest, clock.UtcNow, cancellationToken))
        {
            return DiningErrors.InvalidTransition;
        }

        await db.SaveChangesAsync(cancellationToken);
        await ending.HintAsync(order, cancellationToken);
        return (await views.ForGuestAsync([order], cancellationToken))[0];
    }
}

// ---------- ListOrders (staff: KDS, runners, front desk) ----------

/// <summary><c>open</c>: only orders not yet delivered or ended; <c>stayId</c>: one stay's (the check-out dialog's warning).</summary>
internal sealed record ListOrders(bool OpenOnly, Guid? StayId) : IQuery<Result<IReadOnlyList<OrderResponse>>>;

internal sealed class ListOrdersHandler(DiningDbContext db, ITenantContext tenant, OrderViews views, IClock clock) : IQueryHandler<ListOrders, Result<IReadOnlyList<OrderResponse>>>
{
    public async Task<Result<IReadOnlyList<OrderResponse>>> HandleAsync(ListOrders request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var since = clock.UtcNow.AddHours(-24);
        var query = db.Orders.AsNoTracking().Where(order => order.PropertyId == propertyId);
        query = request.StayId is { } stayId ? query.Where(order => order.StayId == stayId) : query.Where(order => order.PlacedAt >= since || order.DeliveredAt == null);
        if (request.OpenOnly)
        {
            query = query.Where(order => order.Status == OrderStatus.Placed || order.Status == OrderStatus.Accepted || order.Status == OrderStatus.Preparing
                || order.Status == OrderStatus.Ready || order.Status == OrderStatus.PickedUp);
        }

        var orders = await query.OrderBy(order => order.PlacedAt).Take(300).ToListAsync(cancellationToken);
        return Result.Success(await views.ForStaffAsync(orders, cancellationToken));
    }
}

// ---------- Kitchen and runner steps ----------

internal enum OrderStep
{
    Accept,
    Reject,
    Cancel,
    PickUp,
    Deliver,
}

/// <summary>
/// One step of D4 by staff. Kitchen steps (accept, reject, cancel before preparing) need <c>orders.prepare</c>; the runner's
/// (picked up, delivered) <c>orders.deliver</c> — checked by the endpoint. A step that does not follow from the current
/// state is refused (e.g. delivered straight from placed).
/// </summary>
internal sealed record ChangeOrder(Guid OrderId, OrderStep Step) : ICommand<Result<OrderResponse>>;

internal sealed class ChangeOrderHandler(DiningDbContext db, OrderEnding ending, OrderViews views, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<ChangeOrder, Result<OrderResponse>>
{
    public async Task<Result<OrderResponse>> HandleAsync(ChangeOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await db.Orders.SingleOrDefaultAsync(candidate => candidate.Id == request.OrderId, cancellationToken);
        if (order is null)
        {
            return DiningErrors.OrderNotFound;
        }

        var now = clock.UtcNow;
        var moved = request.Step switch
        {
            OrderStep.Accept => order.Accept(now),
            OrderStep.Reject => await ending.RejectAsync(order, OrderEndReason.Kitchen, now, cancellationToken),
            OrderStep.Cancel => await ending.CancelAsync(order, OrderEndReason.Staff, now, cancellationToken),
            OrderStep.PickUp => order.PickUp(now),
            OrderStep.Deliver => order.Deliver(now),
            _ => false,
        };
        if (!moved)
        {
            return DiningErrors.InvalidTransition;
        }

        if (request.Step is OrderStep.Accept or OrderStep.PickUp)
        {
            await publisher.PublishAsync(new OrderStatusChanged(order.Id, order.StayId, order.Status.ToString(), null), cancellationToken);
        }
        else if (request.Step == OrderStep.Deliver && order.StayId is { } stayId)
        {
            // D3: Billing posts the charge on delivery.
            await publisher.PublishAsync(
                new OrderDelivered(order.Id, stayId, order.Total.Amount, order.Total.Currency, order.ChargeToRoom, order.BusinessDate, order.RoomNumber, order.SourceRequestId),
                cancellationToken);
        }

        var saved = await SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await ending.HintAsync(order, cancellationToken);
        return await views.ForStaffAsync(order, cancellationToken);
    }

    public static async Task<Result> SaveAsync(DiningDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return DiningErrors.Concurrent;
        }
    }
}

/// <summary>
/// A station's ticket: start (the order becomes <c>Preparing</c> with its first started ticket) and ready (the order is
/// <c>Ready</c> when all its tickets are). Only after the order was accepted. <c>orders.prepare</c>.
/// </summary>
internal sealed record ChangeTicket(Guid TicketId, bool Ready) : ICommand<Result<OrderResponse>>;

internal sealed class ChangeTicketHandler(DiningDbContext db, OrderViews views, OrderHints hints, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<ChangeTicket, Result<OrderResponse>>
{
    public async Task<Result<OrderResponse>> HandleAsync(ChangeTicket request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ticket = await db.Tickets.SingleOrDefaultAsync(candidate => candidate.Id == request.TicketId, cancellationToken);
        var order = ticket is null ? null : await db.Orders.SingleOrDefaultAsync(candidate => candidate.Id == ticket.OrderId, cancellationToken);
        if (ticket is null || order is null)
        {
            return DiningErrors.TicketNotFound;
        }

        var now = clock.UtcNow;
        string? changed = null;
        if (!request.Ready)
        {
            if (order.Status is not (OrderStatus.Accepted or OrderStatus.Preparing) || !ticket.Start(now))
            {
                return DiningErrors.InvalidTransition;
            }

            if (order.StartPreparing(now))
            {
                changed = order.Status.ToString();
            }
        }
        else
        {
            if (order.Status != OrderStatus.Preparing || !ticket.MarkReady(now))
            {
                return DiningErrors.InvalidTransition;
            }

            var others = await db.Tickets.Where(candidate => candidate.OrderId == order.Id && candidate.Id != ticket.Id).ToListAsync(cancellationToken);
            if (others.All(candidate => candidate.Status == TicketStatus.Ready) && order.MarkReady(now))
            {
                changed = order.Status.ToString();
            }
        }

        if (changed is not null)
        {
            await publisher.PublishAsync(new OrderStatusChanged(order.Id, order.StayId, changed, null), cancellationToken);
        }

        var saved = await ChangeOrderHandler.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await hints.ChangedAsync(order, cancellationToken);
        return await views.ForStaffAsync(order, cancellationToken);
    }
}

// ---------- Losses (F&B manager) ----------

/// <summary>Orders cancelled after preparation started (guest departed): food lost and not billed (ADR-0027 §5). <c>menu.manage</c>.</summary>
internal sealed record ListLosses : IQuery<Result<IReadOnlyList<OrderResponse>>>;

internal sealed class ListLossesHandler(DiningDbContext db, ITenantContext tenant, OrderViews views) : IQueryHandler<ListLosses, Result<IReadOnlyList<OrderResponse>>>
{
    public async Task<Result<IReadOnlyList<OrderResponse>>> HandleAsync(ListLosses request, CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking().Where(order => order.PropertyId == tenant.PropertyId && order.UnbilledLoss).OrderByDescending(order => order.ClosedAt).Take(200).ToListAsync(cancellationToken);
        return Result.Success(await views.ForStaffAsync(orders, cancellationToken));
    }
}

/// <summary>Which permission a staff step needs (matrix note 8, owner 2026-12-25).</summary>
internal static class StepPermissions
{
    public static string For(OrderStep step) => step is OrderStep.PickUp or OrderStep.Deliver ? Permissions.Orders.Deliver : Permissions.Orders.Prepare;
}

// ---------- CancelDeliveredOrder (task 3.5) ----------

/// <summary>
/// D3: the F&amp;B manager (or GM) cancels a delivered order with a reason — a complaint, a wrong dish. The food counts as an
/// unbilled loss; <c>dining.order-cancelled</c> with <c>AfterCharge</c> tells Billing to reverse the room charge (or, once the
/// guest has checked out, to record a late credit). <c>orders.cancel-delivered</c>. Idempotent (E5).
/// </summary>
internal sealed record CancelDeliveredOrder(Guid OrderId, string Reason) : ICommand<Result<OrderResponse>>, IIdempotentCommand;

internal sealed record CancelDeliveredOrderBody(string Reason);

internal sealed class CancelDeliveredOrderValidator : AbstractValidator<CancelDeliveredOrder>
{
    public CancelDeliveredOrderValidator() => RuleFor(request => request.Reason).NotEmpty().MaximumLength(200);
}

internal sealed class CancelDeliveredOrderHandler(DiningDbContext db, OrderEnding ending, OrderViews views, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<CancelDeliveredOrder, Result<OrderResponse>>
{
    public async Task<Result<OrderResponse>> HandleAsync(CancelDeliveredOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await db.Orders.SingleOrDefaultAsync(candidate => candidate.Id == request.OrderId, cancellationToken);
        if (order is null)
        {
            return DiningErrors.OrderNotFound;
        }

        if (!order.CancelAfterDelivery(request.Reason, clock.UtcNow))
        {
            return DiningErrors.InvalidTransition;
        }

        await publisher.PublishAsync(
            new OrderCancelled(
                order.Id, order.StayId, order.EndReason!.Value.ToString(), true, order.Total.Amount, order.Total.Currency, order.RoomNumber, order.ChargeToRoom, order.EndNote),
            cancellationToken);
        var saved = await ChangeOrderHandler.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await ending.HintAsync(order, cancellationToken);
        return await views.ForStaffAsync(order, cancellationToken);
    }
}
