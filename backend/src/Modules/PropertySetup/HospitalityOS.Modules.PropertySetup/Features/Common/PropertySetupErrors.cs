using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.PropertySetup.Features.Common;

/// <summary>Expected failures of the PropertySetup features (codes <c>property.*</c>).</summary>
internal static class PropertySetupErrors
{
    public static readonly Error SettingsNotConfigured =
        Error.NotFound("property.settings_not_configured", "The property's settings have not been configured yet.");

    public static readonly Error CurrencyLocked = Error.BusinessRule(
        "property.currency_locked",
        "The currency of a configured property cannot change: rates and folios are stored in it (B4).");

    public static readonly Error FloorNotFound = Error.NotFound("property.floor_not_found", "The floor does not exist.");

    public static readonly Error FloorNumberTaken = Error.Conflict("property.floor_number_taken", "Another floor of the property has this number.");

    public static readonly Error FloorHasRooms = Error.Conflict("property.floor_has_rooms", "The floor still has rooms; move or remove them first.");

    public static readonly Error RoomTypeNotFound = Error.NotFound("property.room_type_not_found", "The room type does not exist.");

    public static readonly Error RoomTypeCodeTaken = Error.Conflict("property.room_type_code_taken", "Another room type of the property has this code.");

    public static readonly Error RoomTypeHasRooms = Error.Conflict(
        "property.room_type_has_rooms",
        "Rooms (active or inactive) use this room type; it cannot be deleted.");

    public static readonly Error RoomNotFound = Error.NotFound("property.room_not_found", "The room does not exist.");

    public static readonly Error RoomInactive = Error.BusinessRule("property.room_inactive", "The room is not in use; reactivate it first.");

    public static readonly Error RoomNumberTaken = Error.Conflict("property.room_number_taken", "Another room of the property has this number.");

    public static readonly Error DeactivateWithDelete = Error.BusinessRule(
        "property.room_deactivate_with_delete",
        "Take a room out of the inventory with Deactivate, which first checks that no guest is in it or booked into it.");
}
