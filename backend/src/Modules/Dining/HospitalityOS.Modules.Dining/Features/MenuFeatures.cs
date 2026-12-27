using FluentValidation;
using HospitalityOS.BuildingBlocks.Api;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Food;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Infrastructure;
using HospitalityOS.Modules.Guests.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Features;

/// <summary>A menu item as the guest sees it, in the guest's language. <c>Available</c> is false when switched off or sold out.</summary>
internal sealed record GuestMenuItemResponse(Guid Id, string Name, string Description, MoneyDto Price, IReadOnlyList<string> Allergens, bool Available);

internal sealed record GuestMenuSectionResponse(Guid Id, string Name, IReadOnlyList<GuestMenuItemResponse> Items);

internal sealed record GuestOutletResponse(Guid Id, string Name, IReadOnlyList<GuestMenuSectionResponse> Sections);

/// <summary>
/// A food allergy of the guest that the menu can warn about (ADR-0027 §3): <c>Hint</c> when the code was only recognised
/// from the text of an old record. Allergies outside the 14 codes (<c>Other</c>) are not listed — the menu cannot match them.
/// </summary>
internal sealed record GuestAllergenResponse(string Allergen, bool Hint);

internal sealed record GuestMenuResponse(IReadOnlyList<GuestOutletResponse> Outlets, IReadOnlyList<GuestAllergenResponse> MyAllergens);

/// <summary>A menu item for staff: every language, stock and availability.</summary>
internal sealed record MenuItemResponse(
    Guid Id,
    Guid OutletId,
    Guid SectionId,
    IReadOnlyDictionary<string, string> Name,
    IReadOnlyDictionary<string, string> Description,
    MoneyDto Price,
    IReadOnlyList<string> Allergens,
    bool IsAvailable,
    string Station,
    Guid? StockItemId,
    int? StockQuantity);

internal sealed record MenuSectionResponse(Guid Id, Guid OutletId, IReadOnlyDictionary<string, string> Name, int SortOrder);

internal sealed record OutletResponse(Guid Id, string Code, IReadOnlyDictionary<string, string> Name, int AcceptTimeoutMinutes);

internal sealed record MenuResponse(IReadOnlyList<OutletResponse> Outlets, IReadOnlyList<MenuSectionResponse> Sections, IReadOnlyList<MenuItemResponse> Items);

internal sealed record StockItemResponse(Guid Id, string Name, string Unit, int QuantityOnHand, int LowThreshold);

internal static class MenuViews
{
    public static MenuItemResponse ForStaff(MenuItem item, int? stock) => new(
        item.Id, item.OutletId, item.SectionId, LocalizedText.Parse(item.Name), LocalizedText.Parse(item.Description), MoneyDto.From(item.Price),
        item.Allergens, item.IsAvailable, item.Station.ToString(), item.StockItemId, stock);

    public static StockItemResponse ForStaff(StockItem stock) => new(stock.Id, stock.Name, stock.Unit, stock.QuantityOnHand, stock.LowThreshold);
}

/// <summary>Localised texts in a request: known languages only, 1–200 characters, English or at least one language.</summary>
internal static class TextRules
{
    public const int MaxLength = 200;

    public static bool Valid(IReadOnlyDictionary<string, string>? texts, bool required) =>
        texts is null
            ? !required
            : texts.Keys.All(language => LocalizedText.Languages.Contains(language))
                && texts.Values.All(text => text.Length <= MaxLength)
                && (!required || texts.Values.Any(text => !string.IsNullOrWhiteSpace(text)));
}

// ---------- GetMyMenu (guest) ----------

/// <summary>The property's active outlets and their menus in the guest's language, and the guest's allergens to warn about.</summary>
internal sealed record GetMyMenu(string? Language) : IQuery<Result<GuestMenuResponse>>;

internal sealed class GetMyMenuHandler(ITenantContext tenant, ICurrentGuest guest, GuestMenus menus) : IQueryHandler<GetMyMenu, Result<GuestMenuResponse>>
{
    public async Task<Result<GuestMenuResponse>> HandleAsync(GetMyMenu request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || guest.StayId is not { } stayId)
        {
            return DiningErrors.StayNotInHouse;
        }

        return await menus.ForStayAsync(propertyId, stayId, request.Language, cancellationToken);
    }
}

/// <summary>The guest's view of the menus (task 3.4; also the concierge's <c>get_menu</c>, task 4.1): items in the guest's language, sold-out items unavailable, the guest's allergens.</summary>
internal sealed class GuestMenus(DiningDbContext db, IGuestsApi guests, FrontDesk.Contracts.IFrontDeskApi frontDesk)
{
    public async Task<GuestMenuResponse> ForStayAsync(PropertyId propertyId, Guid stayId, string? language, CancellationToken cancellationToken)
    {
        var outlets = await db.Outlets.AsNoTracking().Where(outlet => outlet.PropertyId == propertyId && outlet.IsActive).OrderBy(outlet => outlet.Code).ToListAsync(cancellationToken);
        var outletIds = outlets.Select(outlet => outlet.Id).ToList();
        var sections = await db.Sections.AsNoTracking().Where(section => outletIds.Contains(section.OutletId)).OrderBy(section => section.SortOrder).ToListAsync(cancellationToken);
        var items = await db.Items.AsNoTracking().Where(item => outletIds.Contains(item.OutletId)).OrderBy(item => item.SortOrder).ToListAsync(cancellationToken);
        var soldOut = await db.Stock.AsNoTracking().Where(stock => stock.PropertyId == propertyId && stock.QuantityOnHand <= 0).Select(stock => stock.Id).ToListAsync(cancellationToken);

        var response = outlets.Select(outlet => new GuestOutletResponse(
            outlet.Id,
            LocalizedText.Resolve(outlet.Name, language),
            [.. sections.Where(section => section.OutletId == outlet.Id).Select(section => new GuestMenuSectionResponse(
                section.Id,
                LocalizedText.Resolve(section.Name, language),
                [.. items.Where(item => item.SectionId == section.Id).Select(item => new GuestMenuItemResponse(
                    item.Id,
                    LocalizedText.Resolve(item.Name, language),
                    LocalizedText.Resolve(item.Description, language),
                    MoneyDto.From(item.Price),
                    item.Allergens,
                    item.IsAvailable && !(item.StockItemId is { } stock && soldOut.Contains(stock))))]))]))
            .ToList();

        var needs = await frontDesk.GetInHouseStayAsync(stayId, cancellationToken) is { } stay
            ? await guests.GetFoodNeedsAsync(stay.ReservationId, cancellationToken)
            : FoodNeeds.None;
        var mine = needs.Allergies
            .Select(allergy => EuAllergens.IsCode(allergy.Allergen) ? new GuestAllergenResponse(allergy.Allergen!, false) : allergy.HintCode is { } hint ? new GuestAllergenResponse(hint, true) : null)
            .OfType<GuestAllergenResponse>()
            .GroupBy(allergen => allergen.Allergen)
            .Select(group => group.OrderBy(allergen => allergen.Hint).First())
            .ToList();
        return new GuestMenuResponse(response, mine);
    }
}

// ---------- GetMenu (staff) ----------

internal sealed record GetMenu : IQuery<Result<MenuResponse>>;

internal sealed class GetMenuHandler(DiningDbContext db, ITenantContext tenant) : IQueryHandler<GetMenu, Result<MenuResponse>>
{
    public async Task<Result<MenuResponse>> HandleAsync(GetMenu request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var outlets = await db.Outlets.AsNoTracking().Where(outlet => outlet.PropertyId == propertyId).OrderBy(outlet => outlet.Code).ToListAsync(cancellationToken);
        var outletIds = outlets.Select(outlet => outlet.Id).ToList();
        var sections = await db.Sections.AsNoTracking().Where(section => outletIds.Contains(section.OutletId)).OrderBy(section => section.SortOrder).ToListAsync(cancellationToken);
        var items = await db.Items.AsNoTracking().Where(item => outletIds.Contains(item.OutletId)).OrderBy(item => item.SortOrder).ToListAsync(cancellationToken);
        var stock = await db.Stock.AsNoTracking().Where(row => row.PropertyId == propertyId).ToDictionaryAsync(row => row.Id, row => row.QuantityOnHand, cancellationToken);
        return new MenuResponse(
            [.. outlets.Select(outlet => new OutletResponse(outlet.Id, outlet.Code, LocalizedText.Parse(outlet.Name), outlet.AcceptTimeoutMinutes))],
            [.. sections.Select(section => new MenuSectionResponse(section.Id, section.OutletId, LocalizedText.Parse(section.Name), section.SortOrder))],
            [.. items.Select(item => MenuViews.ForStaff(item, item.StockItemId is { } id && stock.TryGetValue(id, out var quantity) ? quantity : null))]);
    }
}

// ---------- CreateOutlet / CreateMenuSection / CreateMenuItem (menu.manage; the management screens follow in 3.12) ----------

internal sealed record CreateOutlet(string Code, IReadOnlyDictionary<string, string> Name, int? AcceptTimeoutMinutes) : ICommand<Result<OutletResponse>>;

internal sealed class CreateOutletValidator : AbstractValidator<CreateOutlet>
{
    public CreateOutletValidator()
    {
        RuleFor(request => request.Code).NotEmpty().MaximumLength(32).Matches("^[A-Z0-9-]+$").WithMessage("Use capital letters, digits and dashes.");
        RuleFor(request => request.Name).Must(name => TextRules.Valid(name, true)).WithMessage("A name in at least one supported language is required.");
        RuleFor(request => request.AcceptTimeoutMinutes).InclusiveBetween(1, 240);
    }
}

internal sealed class CreateOutletHandler(DiningDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<CreateOutlet, Result<OutletResponse>>
{
    public async Task<Result<OutletResponse>> HandleAsync(CreateOutlet request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        if (await db.Outlets.AnyAsync(outlet => outlet.PropertyId == propertyId && outlet.Code == request.Code, cancellationToken))
        {
            return Error.Conflict("dining.outlet_code_taken", "An outlet with this code exists.");
        }

        var outlet = Outlet.Create(tenant.RequireTenantId(), propertyId, request.Code, LocalizedText.Serialize(request.Name), request.AcceptTimeoutMinutes ?? Outlet.DefaultAcceptTimeoutMinutes, clock.UtcNow);
        db.Outlets.Add(outlet);
        await db.SaveChangesAsync(cancellationToken);
        return new OutletResponse(outlet.Id, outlet.Code, LocalizedText.Parse(outlet.Name), outlet.AcceptTimeoutMinutes);
    }
}

internal sealed record CreateMenuSection(Guid OutletId, IReadOnlyDictionary<string, string> Name, int SortOrder) : ICommand<Result<MenuSectionResponse>>;

internal sealed class CreateMenuSectionHandler(DiningDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<CreateMenuSection, Result<MenuSectionResponse>>
{
    public async Task<Result<MenuSectionResponse>> HandleAsync(CreateMenuSection request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Outlets.AnyAsync(outlet => outlet.Id == request.OutletId && outlet.PropertyId == tenant.PropertyId, cancellationToken))
        {
            return DiningErrors.OutletNotFound;
        }

        if (!TextRules.Valid(request.Name, true))
        {
            return Error.Validation("request.validation_failed", "A name in at least one supported language is required.");
        }

        var section = MenuSection.Create(tenant.RequireTenantId(), request.OutletId, LocalizedText.Serialize(request.Name), request.SortOrder, clock.UtcNow);
        db.Sections.Add(section);
        await db.SaveChangesAsync(cancellationToken);
        return new MenuSectionResponse(section.Id, section.OutletId, LocalizedText.Parse(section.Name), section.SortOrder);
    }
}

internal sealed record CreateMenuItem(
    Guid SectionId,
    IReadOnlyDictionary<string, string> Name,
    IReadOnlyDictionary<string, string>? Description,
    MoneyDto Price,
    IReadOnlyList<string>? Allergens,
    string? Station,
    Guid? StockItemId,
    int SortOrder) : ICommand<Result<MenuItemResponse>>;

internal sealed class CreateMenuItemHandler(DiningDbContext db, ITenantContext tenant, IPropertySetupApi setup, IClock clock) : ICommandHandler<CreateMenuItem, Result<MenuItemResponse>>
{
    public async Task<Result<MenuItemResponse>> HandleAsync(CreateMenuItem request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        // Ids first (another tenant's section or stock item is 404 whatever the body), then the body.
        var section = await db.Sections.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == request.SectionId, cancellationToken);
        if (section is null || !await db.Outlets.AnyAsync(outlet => outlet.Id == section.OutletId && outlet.PropertyId == propertyId, cancellationToken))
        {
            return DiningErrors.OutletNotFound;
        }

        if (request.StockItemId is { } stockId && !await db.Stock.AnyAsync(stock => stock.Id == stockId && stock.PropertyId == propertyId, cancellationToken))
        {
            return DiningErrors.StockItemNotFound;
        }

        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency;
        var price = request.Price?.ToMoneyOrNull();
        string? invalid = true switch
        {
            _ when !TextRules.Valid(request.Name, true) || !TextRules.Valid(request.Description, false) => "Names and descriptions: supported languages, up to 200 characters.",
            _ when price is null || price.IsNegative || price.Currency != currency => $"A price of zero or more in {currency}.",
            _ when (request.Allergens ?? []).Any(code => !EuAllergens.IsCode(code)) => "Allergens are codes of the 14 EU allergens.",
            _ when request.Station is not null && !Enum.IsDefined(typeof(PrepStation), request.Station) => "The station is Kitchen or Bar.",
            _ => null,
        };
        if (invalid is not null)
        {
            return Error.Validation("request.validation_failed", invalid);
        }

        var item = MenuItem.Create(
            tenant.RequireTenantId(), section.OutletId, section.Id, LocalizedText.Serialize(request.Name), LocalizedText.Serialize(request.Description ?? new Dictionary<string, string>()),
            price!, request.Allergens ?? [], request.StockItemId, request.Station is null ? PrepStation.Kitchen : Enum.Parse<PrepStation>(request.Station), request.SortOrder, clock.UtcNow);
        db.Items.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return MenuViews.ForStaff(item, null);
    }
}

// ---------- SetItemAvailability (menu.manage) ----------

internal sealed record SetItemAvailability(Guid ItemId, bool Available) : ICommand<Result<MenuItemResponse>>;

internal sealed class SetItemAvailabilityHandler(DiningDbContext db, ITenantContext tenant, OrderHints hints) : ICommandHandler<SetItemAvailability, Result<MenuItemResponse>>
{
    public async Task<Result<MenuItemResponse>> HandleAsync(SetItemAvailability request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var item = await db.Items.SingleOrDefaultAsync(candidate => candidate.Id == request.ItemId, cancellationToken);
        if (item is null || !await db.Outlets.AnyAsync(outlet => outlet.Id == item.OutletId && outlet.PropertyId == tenant.PropertyId, cancellationToken))
        {
            return DiningErrors.ItemNotFound;
        }

        item.SetAvailable(request.Available);
        await db.SaveChangesAsync(cancellationToken);
        await hints.MenuChangedAsync(cancellationToken);
        return MenuViews.ForStaff(item, null);
    }
}

// ---------- Stock (stock.manage) ----------

internal sealed record ListStockItems : IQuery<Result<IReadOnlyList<StockItemResponse>>>;

internal sealed class ListStockItemsHandler(DiningDbContext db, ITenantContext tenant) : IQueryHandler<ListStockItems, Result<IReadOnlyList<StockItemResponse>>>
{
    public async Task<Result<IReadOnlyList<StockItemResponse>>> HandleAsync(ListStockItems request, CancellationToken cancellationToken) =>
        (await db.Stock.AsNoTracking().Where(stock => stock.PropertyId == tenant.PropertyId).OrderBy(stock => stock.Name).ToListAsync(cancellationToken))
            .Select(MenuViews.ForStaff).ToList();
}

internal sealed record CreateStockItem(string Name, string Unit, int Quantity, int LowThreshold) : ICommand<Result<StockItemResponse>>;

internal sealed class CreateStockItemValidator : AbstractValidator<CreateStockItem>
{
    public CreateStockItemValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(120);
        RuleFor(request => request.Unit).NotEmpty().MaximumLength(16);
        RuleFor(request => request.Quantity).InclusiveBetween(0, 100_000);
        RuleFor(request => request.LowThreshold).InclusiveBetween(0, 100_000);
    }
}

internal sealed class CreateStockItemHandler(DiningDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<CreateStockItem, Result<StockItemResponse>>
{
    public async Task<Result<StockItemResponse>> HandleAsync(CreateStockItem request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var stock = StockItem.Create(tenant.RequireTenantId(), propertyId, request.Name.Trim(), request.Unit.Trim(), request.Quantity, request.LowThreshold, clock.UtcNow);
        db.Stock.Add(stock);
        await db.SaveChangesAsync(cancellationToken);
        return MenuViews.ForStaff(stock);
    }
}

/// <summary>A count or a delivery sets the quantity on hand (a set-based update, so concurrent orders are not lost).</summary>
internal sealed record AdjustStock(Guid StockItemId, int Delta) : ICommand<Result<StockItemResponse>>;

internal sealed class AdjustStockValidator : AbstractValidator<AdjustStock>
{
    public AdjustStockValidator() => RuleFor(request => request.Delta).InclusiveBetween(-100_000, 100_000).NotEqual(0);
}

internal sealed class AdjustStockHandler(DiningDbContext db, ITenantContext tenant, OrderHints hints) : ICommandHandler<AdjustStock, Result<StockItemResponse>>
{
    public async Task<Result<StockItemResponse>> HandleAsync(AdjustStock request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Stock.AnyAsync(stock => stock.Id == request.StockItemId && stock.PropertyId == tenant.PropertyId, cancellationToken))
        {
            return DiningErrors.StockItemNotFound;
        }

        var changed = await db.Database.ExecuteSqlAsync(
            $"UPDATE dining.stock_items SET quantity_on_hand = quantity_on_hand + {request.Delta}, low_signalled = low_signalled AND quantity_on_hand + {request.Delta} <= low_threshold WHERE id = {request.StockItemId} AND quantity_on_hand + {request.Delta} >= 0",
            cancellationToken);
        if (changed != 1)
        {
            return Error.BusinessRule("dining.stock_below_zero", "The stock cannot go below zero.");
        }

        await hints.MenuChangedAsync(cancellationToken);
        return MenuViews.ForStaff(await db.Stock.AsNoTracking().SingleAsync(stock => stock.Id == request.StockItemId, cancellationToken));
    }
}
