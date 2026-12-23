using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Reservations.Features.Common;

/// <summary>Expected failures of the Reservations features (codes <c>reservations.*</c>).</summary>
internal static class ReservationsErrors
{
    public static readonly Error PropertyNotConfigured = Error.BusinessRule(
        "reservations.property_not_configured",
        "The property's settings (time zone, currency) must be configured first.");

    public static readonly Error CancellationPolicyNotFound =
        Error.NotFound("reservations.cancellation_policy_not_found", "The cancellation policy does not exist.");

    public static readonly Error CancellationPolicyCodeTaken =
        Error.Conflict("reservations.cancellation_policy_code_taken", "Another cancellation policy of the property has this code.");

    public static readonly Error RatePlanNotFound = Error.NotFound("reservations.rate_plan_not_found", "The rate plan does not exist.");

    public static readonly Error RatePlanCodeTaken = Error.Conflict("reservations.rate_plan_code_taken", "Another rate plan of the property has this code.");

    public static readonly Error BaseRatePlanExists = Error.Conflict(
        "reservations.base_rate_plan_exists",
        "The property already has its base rate plan (BAR); further plans derive from it.");

    public static readonly Error BaseRatePlanMissing = Error.BusinessRule(
        "reservations.base_rate_plan_missing",
        "Create the base rate plan (BAR) before derived plans.");

    public static readonly Error RatePlanIsDerived = Error.BusinessRule(
        "reservations.rate_plan_derived",
        "A derived plan has no daily rates of its own; edit the base plan's rates.");

    public static readonly Error RoomTypeNotFound = Error.NotFound("reservations.room_type_not_found", "The room type does not exist.");

    public static readonly Error RatesInThePast = Error.BusinessRule(
        "reservations.rates_in_the_past",
        "Daily rates can only be set from the property's current date on.");

    public static readonly Error ArrivalInThePast = Error.BusinessRule(
        "reservations.arrival_in_the_past",
        "The arrival must not be before the property's current date.");

    public static readonly Error NoAvailability = Error.BusinessRule(
        "reservations.no_availability",
        "No availability for the requested room type and dates — the last room was just sold (R1).");

    /// <summary>A check-out's release of nights (F7) met concurrent bookings longer than the retries allow: nothing changed.</summary>
    public static readonly Error InventoryBusy = Error.Conflict(
        "reservations.inventory_busy",
        "Availability is being updated by another booking right now. Try again in a moment.");

    public static readonly Error OccupancyExceeded = Error.BusinessRule(
        "reservations.occupancy_exceeded",
        "The party is larger than the room type's maximum occupancy (R9).");

    public static readonly Error RatePlanNotSellable = Error.BusinessRule(
        "reservations.rate_plan_not_sellable",
        "The rate plan does not exist or is not sold (inactive, or derived from an inactive base plan).");

    public static readonly Error RateNotAvailable = Error.BusinessRule(
        "reservations.rate_not_available",
        "The rate plan has no price for every night of the stay.");

    public static readonly Error ReservationNotFound = Error.NotFound("reservations.not_found", "The reservation does not exist.");

    public static readonly Error StaleVersion = Error.Conflict(
        "reservations.stale_version",
        "The reservation was changed by someone else; reload it and try again.");

    public static readonly Error NotConfirmed = Error.BusinessRule(
        "reservations.not_confirmed",
        "Only a confirmed reservation can be modified or cancelled.");

    public static readonly Error LineNotFound = Error.NotFound("reservations.line_not_found", "The reservation line does not exist.");

    public static readonly Error RoomNotFound = Error.NotFound("reservations.room_not_found", "The room does not exist.");

    public static readonly Error RoomInactive = Error.BusinessRule("reservations.room_inactive", "The room is not in use (deactivated).");

    public static readonly Error RoomTypeMismatch = Error.BusinessRule(
        "reservations.room_type_mismatch",
        "The room is of another type than booked; assign it as an explicit upgrade or downgrade (R7).");

    public static readonly Error RoomOutOfService = Error.BusinessRule(
        "reservations.room_out_of_service",
        "The room is out of order or out of service for some of these nights and takes no new assignment (M3).");

    public static readonly Error RoomAlreadyAssigned = Error.Conflict(
        "reservations.room_already_assigned",
        "The room is already assigned to another reservation for these nights (R6).");

    public static readonly Error ArrivalNotToday = Error.BusinessRule(
        "reservations.arrival_not_today",
        "Only reservations arriving on the current business date can be checked in (F1).");

    public static readonly Error NoRoomAssigned = Error.BusinessRule(
        "reservations.no_room_assigned",
        "The reservation line has no room assigned for tonight; assign one first (F1).");

    public static readonly Error NotInHouse = Error.BusinessRule("reservations.not_in_house", "The reservation is not in house.");

    public static readonly Error ExtensionNotLater = Error.Validation(
        "reservations.extension_not_later",
        "The new departure must be after the current departure.");

    public static readonly Error ExtensionMultiLine = Error.BusinessRule(
        "reservations.extension_multi_line",
        "v0.1 extends reservations with one room only; split the reservation first.");

    public static readonly Error NoCurrentRoom = Error.BusinessRule(
        "reservations.no_current_room",
        "The line has no room assigned for the business date.");

    public static readonly Error SameRoom = Error.Validation("reservations.same_room", "The stay is already in this room.");

    public static readonly Error CurrencyMismatch = Error.BusinessRule(
        "reservations.currency_mismatch",
        "Amounts must be in the property currency (B4).");
}
