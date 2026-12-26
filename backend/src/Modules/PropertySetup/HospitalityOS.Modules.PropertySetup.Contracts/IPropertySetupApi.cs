using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.PropertySetup.Contracts;

/// <summary>
/// Synchronous queries of the property structure for other modules (modules.md §3: Reservations, Billing, FrontDesk,
/// Housekeeping, Maintenance → PropertySetup). Runs inside the caller's unit of work and tenant context, so it only
/// ever sees the current tenant's properties (T1, T2).
/// </summary>
public interface IPropertySetupApi
{
    /// <summary>The property's settings, or <see langword="null"/> when the property has not been configured yet.</summary>
    Task<PropertySettingsInfo?> GetSettingsAsync(PropertyId propertyId, CancellationToken cancellationToken);

    /// <summary>The property's room types with the number of active rooms of each, ordered by code.</summary>
    Task<IReadOnlyList<RoomTypeInfo>> GetRoomTypesAsync(PropertyId propertyId, CancellationToken cancellationToken);

    /// <summary>The property's rooms (active and inactive) with floor and room type, ordered by floor and number.</summary>
    Task<IReadOnlyList<RoomInfo>> GetRoomsAsync(PropertyId propertyId, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the room's row until the caller's unit of work ends and returns it (<see langword="null"/>: no such room of
    /// the property). <paramref name="exclusive"/> is for a deactivation (<c>FOR UPDATE</c>); a room assignment takes a
    /// shared lock (<c>FOR SHARE</c>), so an assignment and a deactivation of the same room never pass their checks at
    /// the same time (ADR-0021). Assignments of the same room do not block each other.
    /// </summary>
    Task<RoomInfo?> LockRoomAsync(PropertyId propertyId, RoomId roomId, bool exclusive, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the room out of the physical inventory (soft delete) in the caller's unit of work and publishes
    /// <c>property.room-changed</c> (<c>isActive: false</c>). Only FrontDesk's guarded deactivation calls it (ADR-0021):
    /// the caller has locked the room and checked that no guest is in it and no segment holds it.
    /// </summary>
    Task<Result> DeactivateRoomAsync(PropertyId propertyId, RoomId roomId, CancellationToken cancellationToken);

    /// <summary>
    /// The active room of the current property whose static QR code is <paramref name="code"/> (G2 path b, ADR-0022), or
    /// <see langword="null"/>. Compares hashes; the code itself is not stored.
    /// </summary>
    Task<RoomInfo?> FindRoomByQrCodeAsync(string code, CancellationToken cancellationToken);
}

/// <summary>
/// The tenant of a scanned static room code, before any tenant is known (ADR-0022): enters the tenant and property of
/// the room through the platform role's three-column lookup. Afterwards <see cref="IPropertySetupApi.FindRoomByQrCodeAsync"/>
/// reads the room under RLS.
/// </summary>
public interface IRoomQrCodeLocator
{
    /// <summary>Sets the scope's tenant context to the code's tenant and property; <see langword="false"/> for an unknown code.</summary>
    Task<bool> EnterTenantAsync(string code, CancellationToken cancellationToken);
}

/// <summary>A physical room as other modules see it (assignment, occupancy, boards).</summary>
public sealed record RoomInfo(RoomId Id, string Number, int Floor, RoomTypeId RoomTypeId, bool IsActive);

/// <summary>What other modules need of the property settings: time zone, currency and the check-in/out policy.</summary>
/// <remarks><c>TimeZoneId</c>: IANA time zone, e.g. <c>Europe/Istanbul</c>.</remarks>
/// <remarks><c>Currency</c>: ISO 4217 code; every amount of the property uses it (rule B4).</remarks>
/// <remarks><c>InspectionRequired</c>: cleaned rooms wait for a supervisor's inspection (H2, Housekeeping, task 2.1).</remarks>
public sealed record PropertySettingsInfo(
    PropertyId PropertyId,
    string TimeZoneId,
    string Currency,
    TimeOnly CheckInTime,
    TimeOnly CheckOutTime,
    decimal ReversalLimit = 0m,
    bool InspectionRequired = false,
    int OosWarningDays = 7,
    string DefaultLanguage = "en")
{
    /// <summary>The property's local calendar date at <paramref name="utcNow"/>.</summary>
    public DateOnly LocalDate(DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId)).DateTime);
}

/// <summary>A room type and the number of its active rooms (the physical count of the inventory, task 1.3).</summary>
public sealed record RoomTypeInfo(
    RoomTypeId Id,
    string Code,
    string Name,
    int BaseOccupancy,
    int MaxOccupancy,
    int ActiveRoomCount);
