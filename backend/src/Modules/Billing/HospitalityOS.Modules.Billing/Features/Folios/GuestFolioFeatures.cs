using HospitalityOS.BuildingBlocks.Api;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Features.Common;
using HospitalityOS.Modules.Billing.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Features.Folios;

/// <summary>
/// One line of the guest's bill: what, when, how much (<c>LowersBalance</c>: a payment or a correction of a charge) — no
/// source ids, payment references or staff. Reversed lines are
/// marked, and their reversal is a line of its own (ADR-0010: nothing disappears from a bill).
/// </summary>
internal sealed record GuestFolioLine(Guid Id, EntryType Type, ChargeCategory? Category, string Description, DateOnly BusinessDate, MoneyDto Amount, bool LowersBalance, bool IsReversed);

internal sealed record GuestFolioResponse(FolioStatus Status, MoneyDto Balance, MoneyDto TotalCharges, MoneyDto TotalPayments, IReadOnlyList<GuestFolioLine> Lines);

/// <summary>The guest's own bill (<c>guest.folio.view-summary</c>): the stay comes from the guest JWT, never from the request.</summary>
internal sealed record GetMyFolio : IQuery<Result<GuestFolioResponse>>;

internal sealed class GetMyFolioHandler(BillingDbContext db, ICurrentGuest guest) : IQueryHandler<GetMyFolio, Result<GuestFolioResponse>>
{
    public async Task<Result<GuestFolioResponse>> HandleAsync(GetMyFolio request, CancellationToken cancellationToken) =>
        guest.StayId is { } stayId ? await GuestFolios.LoadAsync(db, stayId, cancellationToken) : BillingErrors.StayNotInHouse;
}

/// <summary>
/// The concierge's <c>get_my_folio_summary</c> (task 4.1, ADR-0033): the same bill for the stay the orchestrator passes from
/// the guest's session (A1). Reached only through <see cref="Contracts.IGuestFolioSummaries"/>.
/// </summary>
internal sealed record GetStayFolio(Guid StayId) : IQuery<Result<GuestFolioResponse>>;

internal sealed class GetStayFolioHandler(BillingDbContext db) : IQueryHandler<GetStayFolio, Result<GuestFolioResponse>>
{
    public async Task<Result<GuestFolioResponse>> HandleAsync(GetStayFolio request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await GuestFolios.LoadAsync(db, request.StayId, cancellationToken);
    }
}

internal static class GuestFolios
{
    public static async Task<Result<GuestFolioResponse>> LoadAsync(BillingDbContext db, Guid stayId, CancellationToken cancellationToken)
    {
        var folio = await db.Folios.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.StayId == stayId, cancellationToken);
        if (folio is null)
        {
            // Checked in a moment ago: the folio opens from the check-in event; an empty bill until then.
            return BillingErrors.StayNotInHouse;
        }

        var entries = await db.Entries.AsNoTracking().Where(entry => entry.FolioId == folio.Id).OrderBy(entry => entry.PostedAt).ToListAsync(cancellationToken);
        var reversed = entries.Where(entry => entry.ReversesEntryId is not null).Select(entry => entry.ReversesEntryId!.Value).ToHashSet();
        var charges = entries.Where(entry => entry.Type == EntryType.Charge || entry.ReversedType == EntryType.Charge).Sum(entry => entry.SignedAmount);
        var payments = -entries.Where(entry => entry.Type == EntryType.Payment || entry.ReversedType == EntryType.Payment).Sum(entry => entry.SignedAmount);
        return new GuestFolioResponse(
            folio.Status,
            // B2 from the same rows as the lines: the cached balance is read in another statement and could belong to a
            // posting that committed between the two reads (a bill whose lines and balance disagree).
            MoneyDto.From(Money.Of(entries.Sum(entry => entry.SignedAmount), folio.Currency)),
            MoneyDto.From(Money.Of(charges, folio.Currency)),
            MoneyDto.From(Money.Of(payments, folio.Currency)),
            [.. entries.Select(entry => new GuestFolioLine(entry.Id, entry.Type, entry.Category, entry.Description, entry.BusinessDate, MoneyDto.From(entry.Amount), entry.SignedAmount < 0, reversed.Contains(entry.Id)))]);
    }
}

internal static class GuestFolioEndpoints
{
    /// <summary><c>GET /api/guest/folio</c>: the guest's bill, never cached; the guest app reloads it on <c>billing.folio-changed</c>.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/guest").WithTags("Guest").MapGet(
                "/folio",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    http.Response.Headers.CacheControl = "no-store";
                    return (await dispatcher.QueryAsync(new GetMyFolio(), cancellationToken)).ToHttpResult();
                })
            .WithName("GetMyFolio")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireGuestCapability(GuestCapabilities.FolioViewSummary);
    }
}
