using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Maintenance.Contracts;

/// <summary>
/// The work orders still open for the open-items rebuild of the shift handover (owner, 2026-12-26; ADR-0031 amendment): a maintenance job an
/// administrator runs outside normal run time, an orchestrator of the same kind as the Insights rebuild (modules.md §2).
/// Only that job may call it; at run time Notifications learns about work orders from events only. Runs in the caller's
/// tenant context (RLS); no personal data.
/// </summary>
public interface IMaintenanceOpenWork
{
    /// <summary>Work orders of the property neither completed nor cancelled, oldest first.</summary>
    Task<IReadOnlyList<OpenWorkOrder>> ListOpenWorkOrdersAsync(PropertyId propertyId, CancellationToken cancellationToken);
}

/// <summary>An open work order as <c>work-order-created</c> describes it: room and priority, never the description.</summary>
public sealed record OpenWorkOrder(Guid WorkOrderId, Guid? RoomId, string Priority, DateTimeOffset CreatedAt);
