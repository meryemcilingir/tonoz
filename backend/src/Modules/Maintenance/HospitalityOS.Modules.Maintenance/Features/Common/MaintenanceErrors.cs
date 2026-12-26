using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Maintenance.Features.Common;

/// <summary>Expected failures of the Maintenance features (codes <c>maintenance.*</c>).</summary>
internal static class MaintenanceErrors
{
    public static readonly Error PropertyNotConfigured = Error.BusinessRule(
        "maintenance.property_not_configured",
        "The property's settings (time zone) must be configured first.");

    public static readonly Error RoomNotFound = Error.NotFound("maintenance.room_not_found", "The room does not exist in this property.");

    public static readonly Error WorkOrderNotFound = Error.NotFound("maintenance.work_order_not_found", "The work order does not exist.");

    public static readonly Error PeriodNotFound = Error.NotFound("maintenance.period_not_found", "The out-of-order or out-of-service period does not exist.");

    public static readonly Error NotYourWorkOrder = Error.Forbidden(
        "maintenance.not_your_work_order",
        "Only the technician the work order is assigned to (or a maintenance supervisor) can do this.");

    public static readonly Error PhotoNotFound = Error.NotFound("maintenance.photo_not_found", "The photo was not found on this work order.");

    public static readonly Error TooManyPhotos = Error.BusinessRule("maintenance.too_many_photos", "This work order already has the most photos it can have.");

    public static readonly Error WorkOrderNotAssignable = Error.BusinessRule("maintenance.work_order_not_assignable", "Only a work order that has not started can be assigned.");

    public static readonly Error InvalidWorkOrderTransition = Error.BusinessRule(
        "maintenance.invalid_work_order_transition",
        "The work order is not in a state that allows this step (assigned → started → completed).");

    public static readonly Error PeriodInPast = Error.BusinessRule("maintenance.period_in_past", "A period cannot start before the current business date.");

    public static readonly Error PeriodOverlaps = Error.Conflict(
        "maintenance.period_overlaps",
        "The room already has an out-of-order or out-of-service period overlapping these dates.");

    public static readonly Error AlreadyReturned = Error.Conflict("maintenance.already_returned", "The period has already been returned to service.");

    public static readonly Error ConcurrentChange = Error.Conflict("maintenance.concurrent_change", "The work order changed at the same time; reload and try again.");

    public static readonly Error AssigneeNotEligible = Error.BusinessRule(
        "maintenance.assignee_not_eligible",
        "This person cannot be assigned work orders in this hotel.");
}
