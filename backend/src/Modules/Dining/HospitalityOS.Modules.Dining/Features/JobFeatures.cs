using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Features;

/// <summary>
/// Orders nobody accepted (ADR-0027 §1, owner 2026-12-25): an order still <c>Placed</c> after its outlet's accept timeout is
/// rejected (<c>NotAccepted</c>), its stock returns and the guest is told. Scheduled every minute per property.
/// Idempotent: the order's row version makes a concurrent accept and this rejection never both succeed, and an order no
/// longer <c>Placed</c> is left alone.
/// </summary>
internal sealed record RejectUnacceptedOrders : ICommand<Result>
{
    public const string JobName = "dining.accept-timeout";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
}

internal sealed class RejectUnacceptedOrdersHandler(DiningDbContext db, ITenantContext tenant, OrderEnding ending, IClock clock)
    : ICommandHandler<RejectUnacceptedOrders, Result>
{
    public async Task<Result> HandleAsync(RejectUnacceptedOrders request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var now = clock.UtcNow;
        var timeouts = await db.Outlets.AsNoTracking().Where(outlet => outlet.PropertyId == propertyId).ToDictionaryAsync(outlet => outlet.Id, outlet => outlet.AcceptTimeoutMinutes, cancellationToken);
        var placed = await db.Orders.Where(order => order.PropertyId == propertyId && order.Status == OrderStatus.Placed).OrderBy(order => order.PlacedAt).Take(200).ToListAsync(cancellationToken);
        var expired = placed.Where(order => order.PlacedAt.AddMinutes(timeouts.GetValueOrDefault(order.OutletId, Outlet.DefaultAcceptTimeoutMinutes)) <= now).ToList();
        foreach (var order in expired)
        {
            await ending.RejectAsync(order, OrderEndReason.NotAccepted, now, cancellationToken);
        }

        if (expired.Count == 0)
        {
            return Result.Success();
        }

        var saved = await ChangeOrderHandler.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved; // someone accepted one meanwhile: the next run sees the current state
        }

        foreach (var order in expired)
        {
            await ending.HintAsync(order, cancellationToken);
        }

        return Result.Success();
    }
}

/// <summary>
/// Retention of the allergy snapshot (ADR-0027 §2, owner 2026-12-25): cleared from orders delivered or ended more than
/// <see cref="Retention"/> ago. Scheduled every hour per property; a set-based update, idempotent.
/// </summary>
internal sealed record ClearOldAllergySnapshots : ICommand<Result>
{
    public const string JobName = "dining.allergy-retention";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);
}

internal sealed class ClearOldAllergySnapshotsHandler(DiningDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<ClearOldAllergySnapshots, Result>
{
    public async Task<Result> HandleAsync(ClearOldAllergySnapshots request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var now = clock.UtcNow;
        var before = now - ClearOldAllergySnapshots.Retention;
        await db.Orders
            .Where(order => order.PropertyId == propertyId && order.AllergySnapshot != null
                && ((order.DeliveredAt != null && order.DeliveredAt < before) || (order.ClosedAt != null && order.ClosedAt < before)))
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.AllergySnapshot, (string?)null).SetProperty(order => order.AllergySnapshotClearedAt, now), cancellationToken);
        return Result.Success();
    }
}
