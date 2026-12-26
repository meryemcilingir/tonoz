using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts;
using HospitalityOS.Modules.Dining.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.Maintenance.Contracts;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Notifications.Features;

/// <summary>
/// Rebuilds the handover's open items of one property from the current state of the four owning modules (owner,
/// 2026-12-26; ADR-0031 amendment): the read model only knows items whose events it has seen, so requests, orders, late
/// charges and work orders opened before task 3.9 was deployed were missing. A maintenance job, not run time — started
/// by the <c>rebuild-open-items</c> process mode after the migrations (deployment.md), an orchestrator of the same kind as
/// the Insights rebuild (modules.md §2): it is the only Notifications code that calls the modules' open-work queries.
/// </summary>
/// <remarks>
/// Converges on the owning modules: a missing open item is added (opened when the source was), one closed here but open
/// there is opened again, one open here but finished there is closed. Idempotent — a second run with the same state
/// changes no row. Handover snapshots are never touched.
/// </remarks>
internal sealed record RebuildOpenItems : ICommand<Result>
{
    public const string JobName = "notifications.rebuild-open-items";
}

internal sealed class RebuildOpenItemsHandler(
    NotificationsDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IGuestServicesOpenWork requests,
    IDiningOpenWork orders,
    IBillingOpenWork lateCharges,
    IMaintenanceOpenWork workOrders,
    IClock clock) : ICommandHandler<RebuildOpenItems, Result>
{
    public async Task<Result> HandleAsync(RebuildOpenItems request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var rooms = (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id.Value, room => room.Number);
        string? Number(Guid? roomId, string? fallback) => roomId is { } id && rooms.TryGetValue(id, out var number) ? number : fallback;

        // The same fields the opening events carry (OpenItemConsumers), so a rebuilt row reads like one kept from events.
        var open = new List<Source>();
        open.AddRange((await requests.ListOpenRequestsAsync(propertyId, cancellationToken))
            .Select(item => new Source(OpenItemKind.Request, item.RequestId, Number(item.RoomId, null), item.Category, null, null, item.CreatedAt)));
        open.AddRange((await orders.ListOpenOrdersAsync(propertyId, cancellationToken))
            .Select(item => new Source(OpenItemKind.Order, item.OrderId, Number(item.RoomId, item.RoomNumber), null, item.Total, item.Currency, item.PlacedAt)));
        open.AddRange((await lateCharges.ListOpenLateChargesAsync(propertyId, cancellationToken))
            .Select(item => new Source(OpenItemKind.LateCharge, item.LateChargeId, item.RoomNumber, item.Category, item.SignedAmount, item.Currency, item.RecordedAt)));
        open.AddRange((await workOrders.ListOpenWorkOrdersAsync(propertyId, cancellationToken))
            .Select(item => new Source(OpenItemKind.WorkOrder, item.WorkOrderId, Number(item.RoomId, null), item.Priority, null, null, item.CreatedAt)));

        var known = await db.OpenItems.Where(item => item.PropertyId == propertyId).ToListAsync(cancellationToken);
        var byKey = known.ToDictionary(item => (item.Kind, item.SourceId));
        var stillOpen = new HashSet<(OpenItemKind, Guid)>();
        foreach (var source in open)
        {
            stillOpen.Add((source.Kind, source.SourceId));
            if (!byKey.TryGetValue((source.Kind, source.SourceId), out var item))
            {
                db.OpenItems.Add(OpenItem.Open(tenant.RequireTenantId(), propertyId, source.Kind, source.SourceId, source.RoomNumber, source.Detail, source.Amount, source.Currency, source.OpenedAt));
            }
            else if (item.ClosedAt is not null)
            {
                item.Reopen();
            }
        }

        var now = clock.UtcNow;
        foreach (var item in known.Where(item => item.ClosedAt is null && !stillOpen.Contains((item.Kind, item.SourceId))))
        {
            item.Close(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private sealed record Source(OpenItemKind Kind, Guid SourceId, string? RoomNumber, string? Detail, decimal? Amount, string? Currency, DateTimeOffset OpenedAt);
}
