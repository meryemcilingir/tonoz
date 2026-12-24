using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.PropertySetup.Domain.Rooms;

/// <summary>
/// A physical room (entities.md). The number is unique per property. Rooms are never deleted, only deactivated
/// (data-and-persistence.md §2: soft delete for configuration entities); only active rooms count as physical inventory.
/// </summary>
[Audited]
internal sealed class Room
{
    public const int NumberMaxLength = 10;
    public const int MaxFeatures = 30;
    public const int FeatureMaxLength = 50;

    /// <summary>Random bytes of a static room code (ADR-0022: at least 128 bits, never derived from the room).</summary>
    public const int StaticQrCodeBytes = 16;

    private Room(RoomId id, TenantId tenantId, PropertyId propertyId, byte[] staticQrCodeHash, DateTimeOffset createdAt)
    {
        Id = id;
        TenantId = tenantId;
        PropertyId = propertyId;
        StaticQrCodeHash = staticQrCodeHash;
        IsActive = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        Number = string.Empty;
        Features = [];
    }

    public RoomId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string Number { get; private set; }

    public FloorId FloorId { get; private set; }

    public RoomTypeId RoomTypeId { get; private set; }

    public string[] Features { get; private set; }

    /// <summary>
    /// SHA-256 of the unguessable code printed as the in-room QR (G2 path b, ADR-0022). The code itself is never stored:
    /// it is shown once by <see cref="RotateQrCode"/>. It identifies the room, never a stay: the guest app resolves the
    /// room's current stay and asks for the last name. Not audited (a hash of a secret is no business fact).
    /// </summary>
    [NotAudited]
    public byte[] StaticQrCodeHash { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Room Create(
        TenantId tenantId,
        PropertyId propertyId,
        string number,
        FloorId floorId,
        RoomTypeId roomTypeId,
        IEnumerable<string>? features,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        // A code nobody knows: the room gets a printable code when staff rotate it.
        var room = new Room(RoomId.New(clock.UtcNow), tenantId, propertyId, GuestSecret.Hash(GuestSecret.New(StaticQrCodeBytes)), clock.UtcNow);
        room.Apply(number, floorId, roomTypeId, features);
        return room;
    }

    /// <returns>The previous room type when it changed, else <see langword="null"/>.</returns>
    public RoomTypeId? Update(string number, FloorId floorId, RoomTypeId roomTypeId, IEnumerable<string>? features, bool isActive, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var previousType = RoomTypeId;
        Apply(number, floorId, roomTypeId, features);
        IsActive = isActive;
        UpdatedAt = clock.UtcNow;
        return previousType == roomTypeId ? null : previousType;
    }

    /// <returns><see langword="true"/> when the room was active.</returns>
    public bool Deactivate(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (!IsActive)
        {
            return false;
        }

        IsActive = false;
        UpdatedAt = clock.UtcNow;
        return true;
    }

    public static string NormalizeNumber(string number) => SetupText.Require(number, NumberMaxLength).ToUpperInvariant();

    private void Apply(string number, FloorId floorId, RoomTypeId roomTypeId, IEnumerable<string>? features)
    {
        if (floorId.Value == Guid.Empty || roomTypeId.Value == Guid.Empty)
        {
            throw new ArgumentException("A room has a floor and a room type.", nameof(floorId));
        }

        Number = NormalizeNumber(number);
        FloorId = floorId;
        RoomTypeId = roomTypeId;
        Features = SetupText.List(features, MaxFeatures, FeatureMaxLength);
    }

    /// <summary>A new static code for the room's QR card; the old card stops working. Returns the code, shown once.</summary>
    public string RotateQrCode(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var code = GuestSecret.New(StaticQrCodeBytes);
        StaticQrCodeHash = GuestSecret.Hash(code);
        UpdatedAt = clock.UtcNow;
        return code;
    }
}
