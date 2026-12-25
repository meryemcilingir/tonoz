using FluentValidation;
using HospitalityOS.BuildingBlocks.Api;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Features.Common;
using HospitalityOS.Modules.Billing.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Features.Folios;

internal sealed record FolioResponse(Guid Id, Guid StayId, FolioStatus Status, MoneyDto Balance, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, IReadOnlyList<FolioEntryResponse> Entries);

internal sealed record FolioEntryResponse(
    Guid Id,
    EntryType Type,
    MoneyDto Amount,
    string Description,
    ChargeCategory? Category,
    PaymentMethod? PaymentMethod,
    string? SourceType,
    string? SourceId,
    DateOnly BusinessDate,
    Guid? ReversesEntryId,
    bool IsReversed,
    DateTimeOffset PostedAt);

internal static class FolioViews
{
    public static async Task<FolioResponse> DescribeAsync(BillingDbContext db, Folio folio, CancellationToken cancellationToken)
    {
        var entries = await db.Entries.AsNoTracking().Where(entry => entry.FolioId == folio.Id).OrderBy(entry => entry.PostedAt).ToListAsync(cancellationToken);
        var reversed = entries.Where(entry => entry.ReversesEntryId is not null).Select(entry => entry.ReversesEntryId!.Value).ToHashSet();
        return new FolioResponse(
            folio.Id,
            folio.StayId,
            folio.Status,
            // B2 from the same rows as the entries below (a separate read of the cached balance could be torn by a posting).
            MoneyDto.From(Money.Of(entries.Sum(entry => entry.SignedAmount), folio.Currency)),
            folio.OpenedAt,
            folio.ClosedAt,
            [
                .. entries.Select(entry => new FolioEntryResponse(
                    entry.Id, entry.Type, MoneyDto.From(entry.Amount), entry.Description, entry.Category, entry.PaymentMethod, entry.SourceType, entry.SourceId,
                    entry.BusinessDate, entry.ReversesEntryId, reversed.Contains(entry.Id), entry.PostedAt)),
            ]);
    }

    public static Task<Folio?> FindAsync(BillingDbContext db, ITenantContext tenant, Guid folioId, CancellationToken cancellationToken) =>
        db.Folios.SingleOrDefaultAsync(folio => folio.Id == folioId && folio.PropertyId == tenant.PropertyId, cancellationToken);
}

// ---------- GetFolio / FindFolio ----------

/// <summary>A folio by id, or by its stay (<c>stayId</c>).</summary>
internal sealed record GetFolio(Guid? FolioId, Guid? StayId) : IQuery<Result<FolioResponse>>;

internal sealed class GetFolioHandler(BillingDbContext db, ITenantContext tenant) : IQueryHandler<GetFolio, Result<FolioResponse>>
{
    public async Task<Result<FolioResponse>> HandleAsync(GetFolio request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var folio = await db.Folios.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.PropertyId == propertyId && (request.FolioId == null || candidate.Id == request.FolioId) && (request.StayId == null || candidate.StayId == request.StayId),
            cancellationToken);
        return folio is null || (request.FolioId is null && request.StayId is null)
            ? BillingErrors.FolioNotFound
            : await FolioViews.DescribeAsync(db, folio, cancellationToken);
    }
}

// ---------- PostCharge ----------

/// <summary>A manual charge on an open folio, in the property currency (B4). Idempotent (E5).</summary>
internal sealed record PostCharge(Guid FolioId, MoneyDto Amount, string Description, ChargeCategory Category) : ICommand<Result<FolioResponse>>, IIdempotentCommand;

internal sealed record PostChargeBody(MoneyDto Amount, string Description, ChargeCategory Category);

internal sealed class PostChargeValidator : AbstractValidator<PostCharge>
{
    public PostChargeValidator()
    {
        RuleFor(request => request.Amount).PositiveMoney();
        RuleFor(request => request.Description).NotEmpty().MaximumLength(FolioEntry.DescriptionMaxLength);
        RuleFor(request => request.Category).IsInEnum();
    }
}

internal sealed class PostChargeHandler(BillingDbContext db, ITenantContext tenant, Common.Folios folios, IIntegrationEventPublisher publisher, ICurrentUser user, IClock clock)
    : ICommandHandler<PostCharge, Result<FolioResponse>>
{
    public async Task<Result<FolioResponse>> HandleAsync(PostCharge request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var folio = await FolioViews.FindAsync(db, tenant, request.FolioId, cancellationToken);
        var amount = request.Amount.ToMoneyOrNull()!;
        var check = Postable(folio, amount);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var entry = folio!.PostCharge(amount, request.Description, request.Category, sourceType: null, sourceId: null, await folios.BusinessDateAsync(folio.PropertyId, cancellationToken), user.UserId, clock.UtcNow);
        db.Entries.Add(entry);
        var saved = await folios.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new ChargePosted(folio.Id, folio.StayId, entry.Id, amount.Amount, amount.Currency, entry.Category!.Value.ToString(), null, null), cancellationToken);
        return await FolioViews.DescribeAsync(db, folio, cancellationToken);
    }

    internal static Result Postable(Folio? folio, Money amount) =>
        folio is null ? BillingErrors.FolioNotFound
        : !folio.IsOpen ? BillingErrors.FolioClosed
        : amount.Currency != folio.Currency ? BillingErrors.CurrencyMismatch
        : Result.Success();
}

// ---------- RecordPayment ----------

/// <summary>A payment recorded (not processed) on an open folio. Idempotent (E5).</summary>
internal sealed record RecordPayment(Guid FolioId, MoneyDto Amount, PaymentMethod Method, string? Reference) : ICommand<Result<FolioResponse>>, IIdempotentCommand;

internal sealed record RecordPaymentBody(MoneyDto Amount, PaymentMethod Method, string? Reference);

internal sealed class RecordPaymentValidator : AbstractValidator<RecordPayment>
{
    public RecordPaymentValidator()
    {
        RuleFor(request => request.Amount).PositiveMoney();
        RuleFor(request => request.Method).IsInEnum();
        RuleFor(request => request.Reference).MaximumLength(FolioEntry.ReferenceMaxLength);
    }
}

internal sealed class RecordPaymentHandler(BillingDbContext db, ITenantContext tenant, Common.Folios folios, IIntegrationEventPublisher publisher, ICurrentUser user, IClock clock)
    : ICommandHandler<RecordPayment, Result<FolioResponse>>
{
    public async Task<Result<FolioResponse>> HandleAsync(RecordPayment request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var folio = await FolioViews.FindAsync(db, tenant, request.FolioId, cancellationToken);
        var amount = request.Amount.ToMoneyOrNull()!;
        var check = PostChargeHandler.Postable(folio, amount);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var entry = folio!.RecordPayment(amount, request.Method, request.Reference, await folios.BusinessDateAsync(folio.PropertyId, cancellationToken), user.UserId, clock.UtcNow);
        db.Entries.Add(entry);
        var saved = await folios.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new PaymentRecorded(folio.Id, folio.StayId, entry.Id, amount.Amount, amount.Currency, request.Method.ToString()), cancellationToken);
        return await FolioViews.DescribeAsync(db, folio, cancellationToken);
    }
}

// ---------- ReverseEntry ----------

/// <summary>
/// B1: corrects a charge or payment by a reversal entry (the whole amount unless <c>amount</c> is smaller); once per
/// entry. B6: above the property's reversal limit the caller needs <c>folio.reverse-above-limit</c> (FDM, GM), checked
/// here in the handler (resource-based, security-and-authorization.md §2). Idempotent (E5).
/// </summary>
internal sealed record ReverseEntry(Guid FolioId, Guid EntryId, MoneyDto? Amount, string Reason) : ICommand<Result<FolioResponse>>, IIdempotentCommand;

internal sealed record ReverseEntryBody(MoneyDto? Amount, string Reason);

internal sealed class ReverseEntryValidator : AbstractValidator<ReverseEntry>
{
    public ReverseEntryValidator()
    {
        RuleFor(request => request.Amount).PositiveMoney().When(request => request.Amount is not null);
        RuleFor(request => request.Reason).NotEmpty().MaximumLength(FolioEntry.DescriptionMaxLength);
    }
}

internal sealed class ReverseEntryHandler(
    BillingDbContext db,
    ITenantContext tenant,
    Common.Folios folios,
    IPropertySetupApi setup,
    IPermissionResolver permissions,
    IIntegrationEventPublisher publisher,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<ReverseEntry, Result<FolioResponse>>
{
    public async Task<Result<FolioResponse>> HandleAsync(ReverseEntry request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var folio = await FolioViews.FindAsync(db, tenant, request.FolioId, cancellationToken);
        if (folio is null)
        {
            return BillingErrors.FolioNotFound;
        }

        var original = await db.Entries.SingleOrDefaultAsync(entry => entry.Id == request.EntryId && entry.FolioId == folio.Id, cancellationToken);
        if (original is null)
        {
            return BillingErrors.EntryNotFound;
        }

        var amount = request.Amount?.ToMoneyOrNull() ?? original.Amount;
        var check = PostChargeHandler.Postable(folio, amount);
        if (check.IsFailure)
        {
            return check.Error;
        }

        if (original.Type == EntryType.Reversal || amount > original.Amount)
        {
            return BillingErrors.ReversalNotAllowed;
        }

        if (await db.Entries.AnyAsync(entry => entry.ReversesEntryId == original.Id, cancellationToken))
        {
            return BillingErrors.AlreadyReversed;
        }

        var settings = await setup.GetSettingsAsync(folio.PropertyId, cancellationToken);
        var aboveLimit = settings is not null && amount.Amount > settings.ReversalLimit;
        if (aboveLimit && !(await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.Folio.ReverseAboveLimit))
        {
            return BillingErrors.ReversalAboveLimit;
        }

        var reversal = folio.Reverse(original, amount, request.Reason, await folios.BusinessDateAsync(folio.PropertyId, cancellationToken), user.UserId, clock.UtcNow);
        db.Entries.Add(reversal);
        var saved = await folios.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(
            new EntryReversed(folio.Id, folio.StayId, original.Id, reversal.Id, amount.Amount, amount.Currency, request.Reason, aboveLimit),
            cancellationToken);
        return await FolioViews.DescribeAsync(db, folio, cancellationToken);
    }
}

internal static class FolioEndpoints
{
    /// <summary><c>/api/folios</c>: read (folio.view), charges (folio.post-charge), payments (payments.record), reversals (folio.reverse).</summary>
    public static void Map(IEndpointRouteBuilder folios)
    {
        folios.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new GetFolio(id, null), cancellationToken)).ToHttpResult())
            .WithName("GetFolio")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Folio.View);

        folios.MapGet(
                string.Empty,
                async (Guid? stayId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new GetFolio(null, stayId), cancellationToken)).ToHttpResult())
            .WithName("FindFolioByStay")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Folio.View);

        folios.MapPost(
                "/{id:guid}/charges",
                async (Guid id, PostChargeBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new PostCharge(id, body.Amount, body.Description, body.Category), cancellationToken)).ToHttpResult())
            .WithName("PostCharge")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Folio.PostCharge);

        folios.MapPost(
                "/{id:guid}/payments",
                async (Guid id, RecordPaymentBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new RecordPayment(id, body.Amount, body.Method, body.Reference), cancellationToken)).ToHttpResult())
            .WithName("RecordPayment")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Payments.Record);

        folios.MapPost(
                "/{id:guid}/entries/{entryId:guid}/reversal",
                async (Guid id, Guid entryId, ReverseEntryBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ReverseEntry(id, entryId, body.Amount, body.Reason), cancellationToken)).ToHttpResult())
            .WithName("ReverseEntry")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Folio.Reverse);
    }
}
