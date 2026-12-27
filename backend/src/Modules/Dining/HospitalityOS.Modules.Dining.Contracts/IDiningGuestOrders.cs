using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Dining.Contracts;

/// <summary>
/// Room service for the Concierge, the orchestrator that acts for a guest in the chat (task 4.1/4.2, ADR-0033; modules.md
/// §2–3: Concierge → Dining). The stay is passed by the caller, which takes it from the guest's session (A1) — never from a
/// model's output. Each call opens its own unit of work: call it outside one. The same checks as the guest app run (D1,
/// D2, D5): prices come from the menu, never from the caller.
/// </summary>
public interface IDiningGuestOrders
{
    /// <summary>The property's active menus in <paramref name="language"/> (fallback English) for an in-house stay; empty when the stay is not in house.</summary>
    Task<IReadOnlyList<GuestMenuItem>> GetMenuAsync(Guid stayId, string language, CancellationToken cancellationToken);

    /// <summary>
    /// What an order would cost — priced from the menu, every item available, one outlet — without placing it or reserving
    /// stock: the concierge's confirmation card. Fails with Dining's codes (<c>dining.item_unavailable</c>,
    /// <c>dining.stay_not_in_house</c>, <c>dining.mixed_outlets</c>).
    /// </summary>
    Task<Result<OrderQuote>> QuoteAsync(Guid stayId, IReadOnlyList<OrderLineDraft> lines, string language, CancellationToken cancellationToken);

    /// <summary>
    /// Places the order for the stay on the channel <c>Concierge</c> — D1 under the idempotency key the caller set in its
    /// scope (A4), D2 stock reserved atomically, D5 server prices. A replay with the same key returns the same order.
    /// </summary>
    Task<Result<PlacedOrder>> PlaceAsync(Guid stayId, IReadOnlyList<OrderLineDraft> lines, string? notes, string language, CancellationToken cancellationToken);
}

/// <summary>A dish as the concierge sees it: no stock counts, the price from the menu.</summary>
public sealed record GuestMenuItem(Guid Id, Guid OutletId, string Outlet, string Section, string Name, string Description, decimal Price, string Currency, IReadOnlyList<string> Allergens, bool Available);

/// <summary>A line the guest wants: an item of the menu and a quantity (1–20).</summary>
public sealed record OrderLineDraft(Guid MenuItemId, int Quantity, string? Notes);

/// <summary>A priced line of a quote.</summary>
public sealed record QuotedLine(Guid MenuItemId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal, IReadOnlyList<string> Allergens);

/// <summary>
/// A server-computed quote: lines, total, currency, the room it will be charged to, and the guest's coded allergens found
/// in the dishes (a warning, never a statement that anything is safe; D7).
/// </summary>
public sealed record OrderQuote(Guid OutletId, string Outlet, IReadOnlyList<QuotedLine> Lines, decimal Total, string Currency, string? RoomNumber, IReadOnlyList<string> AllergenWarnings);

/// <summary>The placed order: its id, total and the outlet's accept timeout (the earliest the guest hears back).</summary>
public sealed record PlacedOrder(Guid OrderId, decimal Total, string Currency, string Status, int AcceptTimeoutMinutes);
