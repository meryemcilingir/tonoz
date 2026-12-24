using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.FrontDesk.Domain.GuestAccess;

/// <summary>How a guest access token was obtained (G2).</summary>
internal enum GuestAccessChannel
{
    /// <summary>The QR shown or printed by the desk (path a).</summary>
    CheckInQr,

    /// <summary>The static room QR plus the verified last name (path b): one token per guest device.</summary>
    RoomQrVerified,
}

/// <summary>Why a token stopped working.</summary>
internal enum GuestAccessRevocation
{
    /// <summary>The stay checked out (G1), in the check-out transaction.</summary>
    CheckedOut,

    /// <summary>Reception revoked the stay's guest access (lost phone, wrong person).</summary>
    RevokedByStaff,

    /// <summary>A newer check-in QR (or verified device, at the stay's limit) took this token's place.</summary>
    Replaced,
}

/// <summary>
/// A guest's access to one stay (entities.md, rules G1–G4, ADR-0022): the SHA-256 of a 256-bit random secret, valid while
/// it is neither revoked nor expired and its stay is in house. The secret itself exists only in the guest's QR or device.
/// </summary>
internal sealed class GuestAccessToken
{
    /// <summary>Hard cap of a token's life; longer stays get a new QR at the desk.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(30);

    /// <summary>
    /// Active verified devices per stay; one more replaces the oldest. A stay also has at most one check-in QR — a new one
    /// replaces it — so a stay never has more than this plus one active token.
    /// </summary>
    public const int MaxActivePerStay = 10;

    private GuestAccessToken()
    {
        TokenHash = [];
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid StayId { get; private set; }

    public byte[] TokenHash { get; private set; }

    public GuestAccessChannel Channel { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>The receptionist who showed the check-in QR; <see langword="null"/> for a verified device.</summary>
    public UserId? IssuedBy { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public GuestAccessRevocation? RevocationReason { get; private set; }

    /// <summary>A new token for <paramref name="stayId"/>; the returned secret is shown once and never stored.</summary>
    public static (GuestAccessToken Token, string Secret) Issue(
        TenantId tenantId,
        PropertyId propertyId,
        Guid stayId,
        GuestAccessChannel channel,
        UserId? issuedBy,
        DateTimeOffset now)
    {
        var secret = GuestSecret.New(GuestSecret.AccessTokenBytes);
        var token = new GuestAccessToken
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            StayId = stayId,
            TokenHash = GuestSecret.Hash(secret),
            Channel = channel,
            IssuedAt = now,
            ExpiresAt = now + MaxLifetime,
            IssuedBy = issuedBy,
        };
        return (token, secret);
    }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    public void Revoke(GuestAccessRevocation reason, DateTimeOffset now)
    {
        if (RevokedAt is null)
        {
            RevokedAt = now;
            RevocationReason = reason;
        }
    }
}

/// <summary>
/// A failed last-name verification on a room's static QR (G4). Five within <see cref="Window"/> lock the room's
/// verification until the oldest of them leaves the window, whatever IP the attempts come from, or until reception
/// releases the lock (<see cref="GuestVerificationRelease"/>). No name and no IP is kept.
/// </summary>
internal sealed class GuestVerificationFailure
{
    public const int Limit = 5;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private GuestVerificationFailure()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RoomId { get; private set; }

    public DateTimeOffset FailedAt { get; private set; }

    public static GuestVerificationFailure Record(TenantId tenantId, PropertyId propertyId, Guid roomId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        RoomId = roomId,
        FailedAt = now,
    };
}

/// <summary>
/// Reception released a room's verification lock (G4) for the stay in it — the guest is at the desk and proved who they
/// are. Failures up to <see cref="ReleasedAt"/> no longer count. Audited: the insert writes who, when and for which room;
/// the failures themselves stay as they were.
/// </summary>
[Audited]
internal sealed class GuestVerificationRelease
{
    private GuestVerificationRelease()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RoomId { get; private set; }

    public Guid StayId { get; private set; }

    /// <summary>Failures in the window when the lock was released (five or more: the room was locked).</summary>
    public int FailuresCleared { get; private set; }

    public UserId? ReleasedBy { get; private set; }

    public DateTimeOffset ReleasedAt { get; private set; }

    public static GuestVerificationRelease Record(TenantId tenantId, PropertyId propertyId, Guid roomId, Guid stayId, int failuresCleared, UserId? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        RoomId = roomId,
        StayId = stayId,
        FailuresCleared = failuresCleared,
        ReleasedBy = by,
        ReleasedAt = now,
    };
}
