using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.FrontDesk.Features.Common;

/// <summary>Expected failures of the FrontDesk features (codes <c>frontdesk.*</c>).</summary>
internal static class FrontDeskErrors
{
    public static readonly Error PropertyNotConfigured = Error.BusinessRule(
        "frontdesk.property_not_configured",
        "The property's settings (time zone) must be configured first.");

    public static readonly Error NightAuditRunning = Error.Conflict(
        "frontdesk.night_audit_running",
        "Night audit is running for the business date; try again when it has finished.");

    public static readonly Error RoomOutOfService = Error.BusinessRule(
        "frontdesk.room_out_of_service",
        "The room is out of order or out of service and cannot be checked into (M4).");

    public static readonly Error RoomNotReady = Error.BusinessRule(
        "frontdesk.room_not_ready",
        "The room is not clean or inspected yet. Check in anyway only with a reason (F1); the override is audited.");

    public static readonly Error RoomOccupied = Error.Conflict("frontdesk.room_occupied", "The room is occupied by another in-house stay.");

    public static readonly Error AlreadyCheckedIn = Error.Conflict("frontdesk.already_checked_in", "This reservation line is already checked in.");

    public static readonly Error StayNotInHouse = Error.BusinessRule("frontdesk.stay_not_in_house", "The stay is not in house.");

    public static readonly Error StaleVersion = Error.Conflict("frontdesk.stale_version", "The stay was changed by someone else; reload it and try again.");

    public static readonly Error NightAuditTooEarly = Error.BusinessRule(
        "frontdesk.night_audit_too_early",
        "The business date is ahead of the property's calendar date; audit it when that day has come (F8).");

    public static readonly Error NightAuditNotFound = Error.NotFound("frontdesk.night_audit_not_found", "The night audit does not exist.");

    public static readonly Error StayNotFound = Error.NotFound("frontdesk.stay_not_found", "The stay does not exist.");

    /// <summary>Same code as before the deactivation moved here from PropertySetup (ADR-0021).</summary>
    public static readonly Error RoomNotFound = Error.NotFound("property.room_not_found", "The room does not exist.");

    public static readonly Error RoomHasGuest = Error.Conflict(
        "frontdesk.room_has_guest",
        "A guest is staying in this room. Check them out or move them to another room before deactivating it.");

    public static readonly Error RoomHasBookings = Error.Conflict(
        "frontdesk.room_has_bookings",
        "Guests are booked into this room. Move their reservations to another room before deactivating it.");
}
