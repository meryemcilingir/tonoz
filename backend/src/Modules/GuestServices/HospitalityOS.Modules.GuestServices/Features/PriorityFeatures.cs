using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

/// <summary>
/// A manager (<c>requests.manage</c>) — or an automation rule acting as one (ADR-0035) — sets an open request's priority.
/// The queue shows it at once; a task or work order already created keeps its own priority. Idempotent (E5).
/// </summary>
internal sealed record SetServiceRequestPriority(Guid RequestId, string Priority) : ICommand<Result<ServiceRequestResponse>>, IIdempotentCommand;

internal sealed class SetServiceRequestPriorityValidator : AbstractValidator<SetServiceRequestPriority>
{
    public SetServiceRequestPriorityValidator() =>
        RuleFor(request => request.Priority).Must(value => EnumText.IsName<RequestPriority>(value)).WithMessage("Unknown priority.");
}

internal sealed class SetServiceRequestPriorityHandler(GuestServicesDbContext db, RequestHints hints, RequestViews views)
    : ICommandHandler<SetServiceRequestPriority, Result<ServiceRequestResponse>>
{
    public async Task<Result<ServiceRequestResponse>> HandleAsync(SetServiceRequestPriority request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var row = await db.Requests.SingleOrDefaultAsync(candidate => candidate.Id == request.RequestId, cancellationToken);
        if (row is null)
        {
            return GuestServicesErrors.RequestNotFound;
        }

        if (!row.IsActive)
        {
            return GuestServicesErrors.InvalidTransition;
        }

        if (row.SetPriority(Enum.Parse<RequestPriority>(request.Priority)))
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return GuestServicesErrors.Concurrent;
            }

            await hints.ChangedAsync(row, cancellationToken);
        }

        return await views.DescribeOneAsync(row, cancellationToken);
    }
}

/// <summary>Enrichment for automation (ADR-0035): the stay's requests of a category since a time, the automation's own not counted.</summary>
internal sealed record CountStayRequests(Guid StayId, string Category, DateTimeOffset Since) : IQuery<Result<int>>;

internal sealed class CountStayRequestsHandler(GuestServicesDbContext db) : IQueryHandler<CountStayRequests, Result<int>>
{
    public async Task<Result<int>> HandleAsync(CountStayRequests request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!EnumText.TryParse<RequestCategory>(request.Category, out var category))
        {
            return 0;
        }

        return await db.Requests.AsNoTracking().CountAsync(
            row => row.StayId == request.StayId && row.Category == category && row.Channel != RequestChannel.Automation && row.CreatedAt >= request.Since,
            cancellationToken);
    }
}
