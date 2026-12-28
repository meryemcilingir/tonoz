using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Maintenance.Contracts;

/// <summary>
/// What an automation rule may do in Maintenance (ADR-0035; modules.md §2: Automation → Maintenance, orchestrator command):
/// the staff command <c>CreateWorkOrder</c>, in its own unit of work under the caller's idempotency key and automation actor.
/// </summary>
public interface IMaintenanceAutomation
{
    /// <summary>
    /// A work order for a room of the current property. <paramref name="category"/>: <c>Hvac</c>, <c>Plumbing</c>,
    /// <c>Electrical</c>, <c>Furniture</c>, <c>Other</c>; <paramref name="priority"/>: <c>Low</c>, <c>Normal</c>, <c>High</c>,
    /// <c>Urgent</c>. Returns the work order id.
    /// </summary>
    Task<Result<Guid>> CreateWorkOrderAsync(Guid roomId, string category, string priority, string description, CancellationToken cancellationToken);
}
