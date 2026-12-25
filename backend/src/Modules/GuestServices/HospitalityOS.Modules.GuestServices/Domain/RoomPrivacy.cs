using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.GuestServices.Domain;

internal enum PrivacyState
{
    None,
    DoNotDisturb,
    MakeUpRoom,
}

/// <summary>
/// The privacy dimension of a room (ADR-0005), owned by GuestServices: none, Do Not Disturb or Make Up Room. Set by the
/// guest of the in-house stay (or by staff for them); cleared when the stay leaves the room. <see cref="Since"/> starts a
/// DND period; the welfare signal (H4) fires once per period.
/// </summary>
internal sealed class RoomPrivacy
{
    private RoomPrivacy()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RoomId { get; private set; }

    public PrivacyState State { get; private set; }

    /// <summary>The stay that set it, if any.</summary>
    public Guid? StayId { get; private set; }

    public DateTimeOffset Since { get; private set; }

    /// <summary>The property's local date when DND started (consecutive days count from it, H4).</summary>
    public DateOnly? DoNotDisturbSince { get; private set; }

    public DateTimeOffset? WelfareSignalledAt { get; private set; }

    public UserId? ChangedBy { get; private set; }

    public static RoomPrivacy Create(TenantId tenantId, PropertyId propertyId, Guid roomId) =>
        new() { TenantId = tenantId, PropertyId = propertyId, RoomId = roomId, State = PrivacyState.None };

    /// <summary>Returns whether the state changed.</summary>
    public bool Set(PrivacyState state, Guid? stayId, DateOnly localDate, UserId? by, DateTimeOffset now)
    {
        if (state == State)
        {
            return false;
        }

        if (state == PrivacyState.DoNotDisturb)
        {
            DoNotDisturbSince = localDate;
            WelfareSignalledAt = null;
        }
        else
        {
            DoNotDisturbSince = null;
        }

        State = state;
        StayId = state == PrivacyState.None ? null : stayId;
        Since = now;
        ChangedBy = by;
        return true;
    }

    /// <summary>H4: DND for at least <paramref name="days"/> consecutive local days and not signalled yet this period.</summary>
    public bool WelfareCheckDue(DateOnly today, int days) =>
        State == PrivacyState.DoNotDisturb && WelfareSignalledAt is null && DoNotDisturbSince is { } since && today.DayNumber - since.DayNumber >= days;

    public void MarkWelfareSignalled(DateTimeOffset now) => WelfareSignalledAt = now;
}
