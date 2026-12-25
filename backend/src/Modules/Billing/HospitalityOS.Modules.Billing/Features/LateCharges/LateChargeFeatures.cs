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
using Npgsql;

namespace HospitalityOS.Modules.Billing.Features.LateCharges;

internal enum LateChargeStatus
{
    Open,
    Settled,
    WrittenOff,
    Cancelled,
}

internal sealed record LateChargeResolutionResponse(LateChargeOutcome Outcome, PaymentMethod? PaymentMethod, string? PaymentReference, string? Reason, DateOnly BusinessDate, DateTimeOffset ResolvedAt);

internal sealed record LateChargeResponse(
    Guid Id,
    Guid StayId,
    string? RoomNumber,
    LateChargeKind Kind,
    MoneyDto Amount,
    string Description,
    ChargeCategory Category,
    DateOnly BusinessDate,
    DateTimeOffset RecordedAt,
    LateChargeStatus Status,
    LateChargeResolutionResponse? Resolution);

/// <summary>
/// B7 (ADR-0028): the stay's late charges account. <see cref="RecordAsync"/> is called by the consumers with the folio's
/// row lock held and the folio closed; the unique source index makes a second record of the same source impossible.
/// </summary>
internal sealed class LateChargeLedger(BillingDbContext db, Common.Folios folios, IIntegrationEventPublisher publisher, IClock clock)
{
    public async Task<LateCharge> RecordAsync(
        Folio folio, LateChargeKind kind, Money amount, string description, ChargeCategory category, string sourceType, string sourceId, string? roomNumber,
        CancellationToken cancellationToken)
    {
        var charge = LateCharge.Record(
            folio, kind, amount, description, category, sourceType, sourceId, roomNumber, await folios.BusinessDateAsync(folio.PropertyId, cancellationToken), clock.UtcNow);
        db.LateCharges.Add(charge);
        await publisher.PublishAsync(
            new LateChargeRecorded(charge.Id, charge.StayId, charge.FolioId, kind.ToString(), amount.Amount, amount.Currency, category.ToString(), sourceType, sourceId, roomNumber),
            cancellationToken);
        await folios.LateChargesChangedAsync(charge.StayId, cancellationToken);
        return charge;
    }

    public async Task<LateChargeResolution> ResolveAsync(LateCharge charge, LateChargeResolution resolution, bool aboveLimit, CancellationToken cancellationToken)
    {
        db.LateChargeResolutions.Add(resolution);
        await publisher.PublishAsync(
            new LateChargeResolved(
                charge.Id, charge.StayId, charge.Kind.ToString(), resolution.Outcome.ToString(), charge.Amount.Amount, charge.Amount.Currency, charge.Category.ToString(), aboveLimit),
            cancellationToken);
        await folios.LateChargesChangedAsync(charge.StayId, cancellationToken);
        return resolution;
    }

    public static LateChargeResponse Describe(LateCharge charge, LateChargeResolution? resolution) => new(
        charge.Id,
        charge.StayId,
        charge.RoomNumber,
        charge.Kind,
        MoneyDto.From(charge.Amount),
        charge.Description,
        charge.Category,
        charge.BusinessDate,
        charge.RecordedAt,
        resolution is null ? LateChargeStatus.Open : Enum.Parse<LateChargeStatus>(resolution.Outcome.ToString()),
        resolution is null
            ? null
            : new LateChargeResolutionResponse(resolution.Outcome, resolution.PaymentMethod, resolution.PaymentReference, resolution.Reason, resolution.BusinessDate, resolution.ResolvedAt));

    /// <summary>
    /// Matrix note 5: the F&amp;B manager holds <c>folio.view</c> for F&amp;B charges only — a caller who can neither record
    /// payments nor read financial reports sees only <c>FoodAndBeverage</c> late charges.
    /// </summary>
    public static bool FoodAndBeverageOnly(IReadOnlySet<string> permissions) =>
        !permissions.Contains(Permissions.Payments.Record) && !permissions.Contains(Permissions.Reports.Financial);
}

// ---------- ListLateCharges ----------

/// <summary>The property's late charges, open first, newest first; <c>open=false</c> includes resolved ones (last 90 days).</summary>
internal sealed record ListLateCharges(bool OpenOnly, Guid? StayId) : IQuery<Result<IReadOnlyList<LateChargeResponse>>>;

internal sealed class ListLateChargesHandler(BillingDbContext db, ITenantContext tenant, IPermissionResolver permissions, IClock clock)
    : IQueryHandler<ListLateCharges, Result<IReadOnlyList<LateChargeResponse>>>
{
    public async Task<Result<IReadOnlyList<LateChargeResponse>>> HandleAsync(ListLateCharges request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var since = clock.UtcNow.AddDays(-90);
        var query = db.LateCharges.AsNoTracking().Where(charge => charge.PropertyId == propertyId);
        if (LateChargeLedger.FoodAndBeverageOnly(await permissions.GetPermissionsAsync(cancellationToken)))
        {
            query = query.Where(charge => charge.Category == ChargeCategory.FoodAndBeverage);
        }

        query = request.StayId is { } stayId ? query.Where(charge => charge.StayId == stayId) : query.Where(charge => charge.RecordedAt >= since);
        var rows = await query
            .GroupJoin(db.LateChargeResolutions.AsNoTracking(), charge => charge.Id, resolution => resolution.LateChargeId, (charge, resolutions) => new { charge, resolutions })
            .SelectMany(pair => pair.resolutions.DefaultIfEmpty(), (pair, resolution) => new { pair.charge, resolution })
            .Where(row => !request.OpenOnly || row.resolution == null)
            .OrderByDescending(row => row.charge.RecordedAt)
            .Take(300)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<LateChargeResponse>>(
            [.. rows.OrderBy(row => row.resolution is not null).Select(row => LateChargeLedger.Describe(row.charge, row.resolution))]);
    }
}

// ---------- SettleLateCharge / WriteOffLateCharge ----------

/// <summary>B7: the guest paid the late charge (or was refunded the credit) — recorded, not processed. Idempotent (E5).</summary>
internal sealed record SettleLateCharge(Guid LateChargeId, PaymentMethod Method, string? Reference) : ICommand<Result<LateChargeResponse>>, IIdempotentCommand;

internal sealed record SettleLateChargeBody(PaymentMethod Method, string? Reference);

internal sealed class SettleLateChargeValidator : AbstractValidator<SettleLateCharge>
{
    public SettleLateChargeValidator()
    {
        RuleFor(request => request.Method).IsInEnum();
        RuleFor(request => request.Reference).MaximumLength(FolioEntry.ReferenceMaxLength);
    }
}

/// <summary>B7 + B6: the hotel gives the late charge up, with a reason; above the reversal limit only FDM/GM. Idempotent (E5).</summary>
internal sealed record WriteOffLateCharge(Guid LateChargeId, string Reason) : ICommand<Result<LateChargeResponse>>, IIdempotentCommand;

internal sealed record WriteOffLateChargeBody(string Reason);

internal sealed class WriteOffLateChargeValidator : AbstractValidator<WriteOffLateCharge>
{
    public WriteOffLateChargeValidator() => RuleFor(request => request.Reason).NotEmpty().MaximumLength(LateChargeResolution.ReasonMaxLength);
}

internal sealed class ResolveLateChargeHandler(
    BillingDbContext db,
    ITenantContext tenant,
    Common.Folios folios,
    LateChargeLedger ledger,
    IPropertySetupApi setup,
    IPermissionResolver permissions,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<SettleLateCharge, Result<LateChargeResponse>>, ICommandHandler<WriteOffLateCharge, Result<LateChargeResponse>>
{
    public Task<Result<LateChargeResponse>> HandleAsync(SettleLateCharge request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ResolveAsync(
            request.LateChargeId,
            (charge, businessDate) => Task.FromResult((LateChargeResolution.Settle(charge, request.Method, request.Reference, businessDate, user.UserId, clock.UtcNow), false, Result.Success())),
            cancellationToken);
    }

    public Task<Result<LateChargeResponse>> HandleAsync(WriteOffLateCharge request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ResolveAsync(
            request.LateChargeId,
            async (charge, businessDate) =>
            {
                var settings = await setup.GetSettingsAsync(charge.PropertyId, cancellationToken);
                var aboveLimit = settings is not null && charge.Amount.Amount > settings.ReversalLimit;
                var allowed = !aboveLimit || (await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.Folio.ReverseAboveLimit);
                return (LateChargeResolution.WriteOff(charge, request.Reason, businessDate, user.UserId, clock.UtcNow), aboveLimit, allowed ? Result.Success() : BillingErrors.ReversalAboveLimit);
            },
            cancellationToken);
    }

    private async Task<Result<LateChargeResponse>> ResolveAsync(
        Guid lateChargeId, Func<LateCharge, DateOnly, Task<(LateChargeResolution Resolution, bool AboveLimit, Result Allowed)>> resolve, CancellationToken cancellationToken)
    {
        var charge = await db.LateCharges.SingleOrDefaultAsync(candidate => candidate.Id == lateChargeId && candidate.PropertyId == tenant.PropertyId, cancellationToken);
        if (charge is null)
        {
            return BillingErrors.LateChargeNotFound;
        }

        if (await db.LateChargeResolutions.AnyAsync(resolution => resolution.LateChargeId == charge.Id, cancellationToken))
        {
            return BillingErrors.LateChargeResolved;
        }

        var (resolution, aboveLimit, allowed) = await resolve(charge, await folios.BusinessDateAsync(charge.PropertyId, cancellationToken));
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        await ledger.ResolveAsync(charge, resolution, aboveLimit, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return BillingErrors.LateChargeResolved; // resolved at the same moment by someone else (or the order's cancellation)
        }

        return LateChargeLedger.Describe(charge, resolution);
    }
}

internal static class LateChargeEndpoints
{
    /// <summary><c>/api/late-charges</c>: read (folio.view; F&amp;B only for the F&amp;B manager), settle (payments.record), write off (folio.reverse, B6).</summary>
    public static void Map(IEndpointRouteBuilder group)
    {
        group.MapGet(
                string.Empty,
                async (bool? open, Guid? stayId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListLateCharges(open ?? true, stayId), cancellationToken)).ToHttpResult())
            .WithName("ListLateCharges")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Folio.View);

        group.MapPost(
                "/{id:guid}/settlement",
                async (Guid id, SettleLateChargeBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SettleLateCharge(id, body.Method, body.Reference), cancellationToken)).ToHttpResult())
            .WithName("SettleLateCharge")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Payments.Record);

        group.MapPost(
                "/{id:guid}/write-off",
                async (Guid id, WriteOffLateChargeBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new WriteOffLateCharge(id, body.Reason), cancellationToken)).ToHttpResult())
            .WithName("WriteOffLateCharge")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Folio.Reverse);
    }
}
