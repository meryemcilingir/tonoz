using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Dining.Contracts;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Infrastructure;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Features;

// The concierge's room service (tasks 4.1/4.2, ADR-0033): the same rules as the guest app, the stay passed by the
// orchestrator from the guest's session. Reached only through IDiningGuestOrders.

/// <summary>The menu for the concierge's <c>get_menu</c>: every item of the active outlets, flat, in the guest's language.</summary>
internal sealed record GetStayMenu(Guid StayId, string Language) : IQuery<Result<IReadOnlyList<GuestMenuItem>>>;

internal sealed class GetStayMenuHandler(ITenantContext tenant, IFrontDeskApi frontDesk, GuestMenus menus) : IQueryHandler<GetStayMenu, Result<IReadOnlyList<GuestMenuItem>>>
{
    public async Task<Result<IReadOnlyList<GuestMenuItem>>> HandleAsync(GetStayMenu request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || await frontDesk.GetInHouseStayAsync(request.StayId, cancellationToken) is null)
        {
            return Array.Empty<GuestMenuItem>();
        }

        var menu = await menus.ForStayAsync(propertyId, request.StayId, request.Language, cancellationToken);
        return menu.Outlets
            .SelectMany(outlet => outlet.Sections.SelectMany(section => section.Items.Select(item => new GuestMenuItem(
                item.Id, outlet.Id, outlet.Name, section.Name, item.Name, item.Description, Amount(item.Price), item.Price.Currency, item.Allergens, item.Available))))
            .ToList();
    }

    internal static decimal Amount(HospitalityOS.BuildingBlocks.Api.MoneyDto money) => decimal.Parse(money.Amount, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>A priced order without placing it: the concierge's confirmation card (A3).</summary>
internal sealed record QuoteStayOrder(Guid StayId, IReadOnlyList<OrderLineDraft> Lines, string Language) : IQuery<Result<OrderQuote>>;

internal sealed class QuoteStayOrderValidator : AbstractValidator<QuoteStayOrder>
{
    public QuoteStayOrderValidator()
    {
        RuleFor(request => request.Lines).NotEmpty().Must(lines => lines is null || lines.Count <= PlaceMyOrder.MaxLines);
        RuleForEach(request => request.Lines).ChildRules(line =>
        {
            line.RuleFor(value => value.Quantity).InclusiveBetween(1, PlaceMyOrder.MaxQuantity);
            line.RuleFor(value => value.Notes).MaximumLength(OrderLine.NotesMaxLength);
        });
    }
}

internal sealed class QuoteStayOrderHandler(ITenantContext tenant, IFrontDeskApi frontDesk, IPropertySetupApi setup, GuestMenus menus)
    : IQueryHandler<QuoteStayOrder, Result<OrderQuote>>
{
    public async Task<Result<OrderQuote>> HandleAsync(QuoteStayOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || await frontDesk.GetInHouseStayAsync(request.StayId, cancellationToken) is not { } stay)
        {
            return DiningErrors.StayNotInHouse;
        }

        var menu = await menus.ForStayAsync(propertyId, request.StayId, request.Language, cancellationToken);
        var items = menu.Outlets
            .SelectMany(outlet => outlet.Sections.SelectMany(section => section.Items.Select(item => (Outlet: outlet, Item: item))))
            .ToDictionary(entry => entry.Item.Id);
        if (request.Lines.Any(line => !items.TryGetValue(line.MenuItemId, out var entry) || !entry.Item.Available))
        {
            return DiningErrors.ItemUnavailable;
        }

        var outlets = request.Lines.Select(line => items[line.MenuItemId].Outlet.Id).Distinct().ToList();
        if (outlets.Count != 1)
        {
            return DiningErrors.MixedOutlets;
        }

        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency ?? items[request.Lines[0].MenuItemId].Item.Price.Currency;
        var lines = request.Lines
            .Select(line =>
            {
                var item = items[line.MenuItemId].Item;
                return new QuotedLine(item.Id, item.Name, line.Quantity, GetStayMenuHandler.Amount(item.Price), GetStayMenuHandler.Amount(item.Price) * line.Quantity, item.Allergens);
            })
            .ToList();
        var room = (await setup.GetRoomsAsync(propertyId, cancellationToken)).FirstOrDefault(candidate => candidate.Id.Value == stay.RoomId)?.Number;
        var mine = menu.MyAllergens.Select(allergen => allergen.Allergen).ToHashSet(StringComparer.Ordinal);
        var warnings = lines.SelectMany(line => line.Allergens).Where(mine.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var outlet = items[request.Lines[0].MenuItemId].Outlet;
        return new OrderQuote(outlet.Id, outlet.Name, lines, lines.Sum(line => line.LineTotal), currency, room, warnings);
    }
}

/// <summary>
/// The concierge's order for the session's stay (task 4.2): D1 by the idempotency key the concierge set for the step
/// (<c>concierge:{conversation}:{invocation}</c>, A4), then the same placement as the guest app on the channel <c>Concierge</c>.
/// </summary>
internal sealed record PlaceStayOrder(Guid StayId, IReadOnlyList<OrderLineDraft> Lines, string? Notes, string Language) : ICommand<Result<PlacedOrder>>, IIdempotentCommand;

internal sealed class PlaceStayOrderValidator : AbstractValidator<PlaceStayOrder>
{
    public PlaceStayOrderValidator()
    {
        RuleFor(request => request.Lines).NotEmpty().Must(lines => lines is null || lines.Count <= PlaceMyOrder.MaxLines);
        RuleForEach(request => request.Lines).ChildRules(line =>
        {
            line.RuleFor(value => value.Quantity).InclusiveBetween(1, PlaceMyOrder.MaxQuantity);
            line.RuleFor(value => value.Notes).MaximumLength(OrderLine.NotesMaxLength);
        });
        RuleFor(request => request.Notes).MaximumLength(Order.NotesMaxLength);
        RuleFor(request => request.Language).MaximumLength(8);
    }
}

internal sealed class PlaceStayOrderHandler(DiningDbContext db, ITenantContext tenant, OrderPlacement placement) : ICommandHandler<PlaceStayOrder, Result<PlacedOrder>>
{
    public async Task<Result<PlacedOrder>> HandleAsync(PlaceStayOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return DiningErrors.StayNotInHouse;
        }

        var wanted = request.Lines.Select(line => line.MenuItemId).Distinct().ToList();
        var outlets = await db.Items.AsNoTracking().Where(item => wanted.Contains(item.Id)).Select(item => item.OutletId).Distinct().ToListAsync(cancellationToken);
        if (outlets.Count != 1)
        {
            return outlets.Count == 0 ? DiningErrors.ItemUnavailable : DiningErrors.MixedOutlets;
        }

        var placed = await placement.PlaceAsync(
            propertyId, request.StayId, outlets[0], [.. request.Lines.Select(line => new OrderLineRequest(line.MenuItemId, line.Quantity, line.Notes))], request.Notes, request.Language,
            OrderChannel.Concierge, cancellationToken);
        if (placed.IsFailure)
        {
            return placed.Error;
        }

        var timeout = await db.Outlets.AsNoTracking().Where(outlet => outlet.Id == outlets[0]).Select(outlet => outlet.AcceptTimeoutMinutes).SingleAsync(cancellationToken);
        return new PlacedOrder(placed.Value.Id, placed.Value.Total.Amount, placed.Value.Total.Currency, placed.Value.Status.ToString(), timeout);
    }
}
