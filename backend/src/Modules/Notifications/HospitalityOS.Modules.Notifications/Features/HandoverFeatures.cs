using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Notifications.Features;

/// <summary>An open item as the screens show it; <c>ClosedAt</c> (detail only): it was finished after the handover.</summary>
internal sealed record OpenItemResponse(string Kind, Guid SourceId, string? RoomNumber, string? Detail, decimal? Amount, string? Currency, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt = null);

internal sealed record HandoverSummaryResponse(
    Guid Id,
    string Shift,
    Guid PreparedBy,
    string? PreparedByName,
    DateTimeOffset PreparedAt,
    Guid? ApprovedBy,
    string? ApprovedByName,
    DateTimeOffset? ApprovedAt,
    IReadOnlyDictionary<string, int> Counts);

internal sealed record HandoverResponse(
    Guid Id,
    string Shift,
    string? Note,
    Guid PreparedBy,
    string? PreparedByName,
    DateTimeOffset PreparedAt,
    Guid? ApprovedBy,
    string? ApprovedByName,
    DateTimeOffset? ApprovedAt,
    bool MayApprove,
    IReadOnlyList<OpenItemResponse> Items);

internal static class HandoverErrors
{
    public static readonly Error NotFound = Error.NotFound("notifications.handover_not_found", "The handover does not exist.");

    public static readonly Error AlreadyApproved = Error.Conflict("notifications.handover_already_approved", "This handover has already been approved.");

    public static readonly Error OwnHandover = Error.BusinessRule("notifications.handover_own", "A handover is approved by someone other than the person who prepared it.");
}

internal static class HandoverViews
{
    /// <summary>Request, Order, LateCharge, WorkOrder: the order the screens group them in.</summary>
    public static readonly string[] Kinds = Enum.GetNames<OpenItemKind>();

    public static OpenItemResponse Describe(OpenItem item) =>
        new(item.Kind.ToString(), item.SourceId, item.RoomNumber, item.Detail, item.Amount, item.Currency, item.OpenedAt);

    /// <summary>Display names of this property's staff (everyone holds <c>handover.view</c>): screens never show ids.</summary>
    public static async Task<IReadOnlyDictionary<UserId, string>> NamesAsync(IIdentityApi identity, CancellationToken cancellationToken) =>
        (await identity.ListWithPermissionAsync(Permissions.Handover.View, cancellationToken)).ToDictionary(member => member.Id, member => member.DisplayName);

    public static IQueryable<OpenItem> OpenNow(NotificationsDbContext db, PropertyId propertyId) =>
        db.OpenItems.AsNoTracking().Where(item => item.PropertyId == propertyId && item.ClosedAt == null).OrderBy(item => item.Kind).ThenBy(item => item.OpenedAt);
}

// ---------- ListOpenItems ----------

/// <summary>What a handover prepared now would list (task 3.9): open requests, orders, late charges and work orders.</summary>
internal sealed record ListOpenItems : IQuery<Result<IReadOnlyList<OpenItemResponse>>>;

internal sealed class ListOpenItemsHandler(NotificationsDbContext db, ITenantContext tenant) : IQueryHandler<ListOpenItems, Result<IReadOnlyList<OpenItemResponse>>>
{
    public async Task<Result<IReadOnlyList<OpenItemResponse>>> HandleAsync(ListOpenItems request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var items = await HandoverViews.OpenNow(db, propertyId).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<OpenItemResponse>>([.. items.Select(HandoverViews.Describe)]);
    }
}

// ---------- PrepareHandover ----------

/// <summary>
/// The outgoing shift hands over (task 3.9, ADR-0031): its note and a snapshot of everything still open. Whoever may approve
/// handovers in this property (<c>handover.approve</c>) is told — except the author, who cannot approve their own.
/// </summary>
internal sealed record PrepareHandover(string Shift, string? Note) : ICommand<Result<HandoverResponse>>;

internal sealed class PrepareHandoverValidator : AbstractValidator<PrepareHandover>
{
    public PrepareHandoverValidator()
    {
        RuleFor(request => request.Shift).Must(shift => Enum.TryParse<HandoverShift>(shift, ignoreCase: false, out _)).WithMessage("Choose the shift.");
        RuleFor(request => request.Note).MaximumLength(Handover.NoteMaxLength);
    }
}

internal sealed class PrepareHandoverHandler(NotificationsDbContext db, ITenantContext tenant, ICurrentUser user, IIdentityApi identity, Notifier notifier, IClock clock)
    : ICommandHandler<PrepareHandover, Result<HandoverResponse>>
{
    public async Task<Result<HandoverResponse>> HandleAsync(PrepareHandover request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var me = user.UserId!.Value;
        var handover = Handover.Prepare(tenant.RequireTenantId(), propertyId, Enum.Parse<HandoverShift>(request.Shift), request.Note, me, clock.UtcNow);
        var open = await HandoverViews.OpenNow(db, propertyId).ToListAsync(cancellationToken);
        var items = open.Select(item => HandoverItem.From(handover, item)).ToList();
        db.Handovers.Add(handover);
        db.HandoverItems.AddRange(items);
        await db.SaveChangesAsync(cancellationToken);

        var approvers = (await identity.ListWithPermissionAsync(Permissions.Handover.Approve, cancellationToken)).Select(approver => approver.Id).Where(id => id != me).ToList();
        await notifier.ToUsersAsync(
            handover.TenantId,
            propertyId,
            handover.Id,
            approvers,
            NotificationKinds.HandoverPosted,
            "info",
            new() { ["shift"] = handover.Shift.ToString(), ["count"] = items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            $"/handovers/{handover.Id}",
            cancellationToken);
        return HandoverDetail.Of(handover, [.. open.Select(HandoverViews.Describe)], mayApprove: false, await HandoverViews.NamesAsync(identity, cancellationToken));
    }
}

// ---------- ListHandovers / GetHandover ----------

internal sealed record ListHandovers : IQuery<Result<IReadOnlyList<HandoverSummaryResponse>>>
{
    public const int Limit = 30;
}

internal sealed class ListHandoversHandler(NotificationsDbContext db, ITenantContext tenant, IIdentityApi identity) : IQueryHandler<ListHandovers, Result<IReadOnlyList<HandoverSummaryResponse>>>
{
    public async Task<Result<IReadOnlyList<HandoverSummaryResponse>>> HandleAsync(ListHandovers request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var handovers = await db.Handovers.AsNoTracking().Where(handover => handover.PropertyId == propertyId).OrderByDescending(handover => handover.PreparedAt).Take(ListHandovers.Limit).ToListAsync(cancellationToken);
        var ids = handovers.Select(handover => handover.Id).ToList();
        var counts = await db.HandoverItems.AsNoTracking()
            .Where(item => ids.Contains(item.HandoverId))
            .GroupBy(item => new { item.HandoverId, item.Kind })
            .Select(group => new { group.Key.HandoverId, group.Key.Kind, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var names = await HandoverViews.NamesAsync(identity, cancellationToken);
        return Result.Success<IReadOnlyList<HandoverSummaryResponse>>([.. handovers.Select(handover => new HandoverSummaryResponse(
            handover.Id,
            handover.Shift.ToString(),
            handover.PreparedBy.Value,
            names.GetValueOrDefault(handover.PreparedBy),
            handover.PreparedAt,
            handover.ApprovedBy?.Value,
            handover.ApprovedBy is { } approver ? names.GetValueOrDefault(approver) : null,
            handover.ApprovedAt,
            HandoverViews.Kinds.ToDictionary(kind => kind, kind => counts.Where(count => count.HandoverId == handover.Id && count.Kind.ToString() == kind).Sum(count => count.Count))))]);
    }
}

internal sealed record GetHandover(Guid HandoverId) : IQuery<Result<HandoverResponse>>;

internal sealed class GetHandoverHandler(NotificationsDbContext db, ITenantContext tenant, ICurrentUser user, IPermissionResolver permissions, IIdentityApi identity) : IQueryHandler<GetHandover, Result<HandoverResponse>>
{
    public async Task<Result<HandoverResponse>> HandleAsync(GetHandover request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var handover = await db.Handovers.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == request.HandoverId && candidate.PropertyId == tenant.PropertyId, cancellationToken);
        if (handover is null)
        {
            return HandoverErrors.NotFound;
        }

        var items = await db.HandoverItems.AsNoTracking().Where(item => item.HandoverId == handover.Id).OrderBy(item => item.Kind).ThenBy(item => item.OpenedAt).ToListAsync(cancellationToken);
        var sources = items.Select(item => item.SourceId).ToList();
        var closed = await db.OpenItems.AsNoTracking().Where(item => sources.Contains(item.SourceId) && item.ClosedAt != null).ToDictionaryAsync(item => (item.Kind, item.SourceId), item => item.ClosedAt, cancellationToken);
        var mayApprove = !handover.IsApproved && handover.PreparedBy != user.UserId
            && (await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.Handover.Approve);
        return HandoverDetail.Of(
            handover,
            [.. items.Select(item => new OpenItemResponse(item.Kind.ToString(), item.SourceId, item.RoomNumber, item.Detail, item.Amount, item.Currency, item.OpenedAt, closed.GetValueOrDefault((item.Kind, item.SourceId))))],
            mayApprove,
            await HandoverViews.NamesAsync(identity, cancellationToken));
    }
}

internal static class HandoverDetail
{
    public static HandoverResponse Of(Handover handover, IReadOnlyList<OpenItemResponse> items, bool mayApprove, IReadOnlyDictionary<UserId, string> names) =>
        new(
            handover.Id,
            handover.Shift.ToString(),
            handover.Note,
            handover.PreparedBy.Value,
            names.GetValueOrDefault(handover.PreparedBy),
            handover.PreparedAt,
            handover.ApprovedBy?.Value,
            handover.ApprovedBy is { } approver ? names.GetValueOrDefault(approver) : null,
            handover.ApprovedAt,
            mayApprove,
            items);
}

// ---------- ApproveHandover ----------

/// <summary>
/// The incoming shift's supervisor approves the handover (task 3.9): once, never by its author, only with
/// <c>handover.approve</c> (the endpoint's permission). Two approvals at the same moment: the row version lets one win, the
/// other gets 409 like a second approval later. The author is told.
/// </summary>
internal sealed record ApproveHandover(Guid HandoverId) : ICommand<Result<HandoverResponse>>;

internal sealed class ApproveHandoverHandler(NotificationsDbContext db, ITenantContext tenant, ICurrentUser user, IIdentityApi identity, Notifier notifier, IClock clock)
    : ICommandHandler<ApproveHandover, Result<HandoverResponse>>
{
    public async Task<Result<HandoverResponse>> HandleAsync(ApproveHandover request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var handover = await db.Handovers.SingleOrDefaultAsync(candidate => candidate.Id == request.HandoverId && candidate.PropertyId == tenant.PropertyId, cancellationToken);
        if (handover is null)
        {
            return HandoverErrors.NotFound;
        }

        var me = user.UserId!.Value;
        if (handover.IsApproved)
        {
            return HandoverErrors.AlreadyApproved;
        }

        if (handover.PreparedBy == me)
        {
            return HandoverErrors.OwnHandover;
        }

        handover.Approve(me, clock.UtcNow);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return HandoverErrors.AlreadyApproved; // approved by someone else at the same moment
        }

        await notifier.ToUsersAsync(
            handover.TenantId, handover.PropertyId, Guid.CreateVersion7(clock.UtcNow), [handover.PreparedBy], NotificationKinds.HandoverApproved, "info",
            new() { ["shift"] = handover.Shift.ToString() }, $"/handovers/{handover.Id}", cancellationToken);
        var items = await db.HandoverItems.AsNoTracking().Where(item => item.HandoverId == handover.Id).OrderBy(item => item.Kind).ThenBy(item => item.OpenedAt).ToListAsync(cancellationToken);
        return HandoverDetail.Of(
            handover,
            [.. items.Select(item => new OpenItemResponse(item.Kind.ToString(), item.SourceId, item.RoomNumber, item.Detail, item.Amount, item.Currency, item.OpenedAt))],
            mayApprove: false,
            await HandoverViews.NamesAsync(identity, cancellationToken));
    }
}

internal static class HandoverEndpoints
{
    /// <summary>
    /// <c>/api/handovers</c>: list and detail (<c>handover.view</c>), the open items and preparing one (<c>handover.write</c>),
    /// approving one (<c>handover.approve</c>).
    /// </summary>
    public static void Map(IEndpointRouteBuilder handovers)
    {
        handovers.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListHandovers(), cancellationToken)).ToHttpResult())
            .WithName("ListHandovers")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Handover.View);

        handovers.MapGet(
                "/open-items",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListOpenItems(), cancellationToken)).ToHttpResult())
            .WithName("ListHandoverOpenItems")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Handover.Write);

        handovers.MapPost(
                string.Empty,
                async (PrepareHandover request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(request, cancellationToken)).ToHttpResult(created => TypedResults.Created($"/api/handovers/{created.Id}", created)))
            .WithName("PrepareHandover")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Handover.Write);

        handovers.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetHandover(id), cancellationToken)).ToHttpResult())
            .WithName("GetHandover")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Handover.View);

        handovers.MapPost(
                "/{id:guid}/approval",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new ApproveHandover(id), cancellationToken)).ToHttpResult())
            .WithName("ApproveHandover")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Handover.Approve);
    }
}
