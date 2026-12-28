using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.Maintenance.Contracts;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Features.WorkOrders;

namespace HospitalityOS.Modules.Maintenance.Api;

/// <summary><see cref="IMaintenanceAutomation"/>: the staff command through Maintenance's dispatcher (validation, unit of work, idempotency).</summary>
internal sealed class MaintenanceAutomation(IDispatcher dispatcher) : IMaintenanceAutomation
{
    public static readonly Error InvalidValue = Error.Validation("maintenance.invalid_work_order", "Unknown category or priority.");

    public async Task<Result<Guid>> CreateWorkOrderAsync(Guid roomId, string category, string priority, string description, CancellationToken cancellationToken)
    {
        if (!Enum.GetNames<WorkOrderCategory>().Contains(category, StringComparer.Ordinal) || !Enum.GetNames<WorkOrderPriority>().Contains(priority, StringComparer.Ordinal))
        {
            return InvalidValue;
        }

        var created = await dispatcher.SendAsync(
            new CreateWorkOrder(roomId, null, Enum.Parse<WorkOrderCategory>(category), Enum.Parse<WorkOrderPriority>(priority), description),
            cancellationToken);
        return created.IsSuccess ? created.Value.Id : created.Error;
    }
}
