using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.Dining.Contracts;
using HospitalityOS.Modules.Dining.Features;

namespace HospitalityOS.Modules.Dining.Api;

/// <summary>
/// <see cref="IDiningGuestOrders"/> for the Concierge (ADR-0033): every call goes through Dining's own dispatcher pipeline —
/// validation, its own unit of work, and for placement the idempotency behaviour (D1) — exactly as the guest app's calls.
/// </summary>
internal sealed class DiningGuestOrders(IDispatcher dispatcher) : IDiningGuestOrders
{
    public async Task<IReadOnlyList<GuestMenuItem>> GetMenuAsync(Guid stayId, string language, CancellationToken cancellationToken)
    {
        var menu = await dispatcher.QueryAsync(new GetStayMenu(stayId, language), cancellationToken);
        return menu.IsSuccess ? menu.Value : [];
    }

    public Task<Result<OrderQuote>> QuoteAsync(Guid stayId, IReadOnlyList<OrderLineDraft> lines, string language, CancellationToken cancellationToken) =>
        dispatcher.QueryAsync(new QuoteStayOrder(stayId, lines, language), cancellationToken);

    public Task<Result<PlacedOrder>> PlaceAsync(Guid stayId, IReadOnlyList<OrderLineDraft> lines, string? notes, string language, CancellationToken cancellationToken) =>
        dispatcher.SendAsync(new PlaceStayOrder(stayId, lines, notes, language), cancellationToken);
}
