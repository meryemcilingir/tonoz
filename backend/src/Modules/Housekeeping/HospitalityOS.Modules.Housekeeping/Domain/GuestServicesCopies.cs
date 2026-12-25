using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Housekeeping.Domain;

internal enum RoomPrivacyState
{
    None,
    DoNotDisturb,
    MakeUpRoom,
}

/// <summary>
/// Housekeeping's copy of a room's privacy dimension (from <c>guestservices.room-privacy-changed</c>; Housekeeping may not
/// call GuestServices): DND defers stayovers (H4) and shows on the housekeeper's card; MUR raises the room's priority.
/// </summary>
internal sealed class RoomPrivacyCopy
{
    private RoomPrivacyCopy()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public RoomId RoomId { get; private set; }

    public RoomPrivacyState State { get; private set; }

    public DateTimeOffset Since { get; private set; }

    public static RoomPrivacyCopy Create(TenantId tenantId, PropertyId propertyId, RoomId roomId) =>
        new() { TenantId = tenantId, PropertyId = propertyId, RoomId = roomId };

    public void Set(RoomPrivacyState state, DateTimeOffset since)
    {
        State = state;
        Since = since;
    }
}

/// <summary>
/// An early check-in request for one reservation line (task 3.3, from <c>guestservices.service-request-routed</c>). The
/// bonus goes to the tasks of the room the line holds today (<see cref="ExpectedArrival"/>), so it follows assignments
/// and reassignments; it ends when the line checks in or the request is cancelled.
/// </summary>
internal sealed class EarlyCheckIn
{
    private EarlyCheckIn()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RequestId { get; private set; }

    public Guid LineId { get; private set; }

    public DateTimeOffset RequestedFor { get; private set; }

    public static EarlyCheckIn Create(TenantId tenantId, PropertyId propertyId, Guid requestId, Guid lineId, DateTimeOffset requestedFor) =>
        new() { TenantId = tenantId, PropertyId = propertyId, RequestId = requestId, LineId = lineId, RequestedFor = requestedFor };
}

/// <summary>
/// "Leave and come back later" (owner, 2026-12-25): a housekeeper left a started task because the room is on DND.
/// Audited: the insert writes who, when and which task, so the deferral is never silent.
/// </summary>
[Audited]
internal sealed class TaskDeferral
{
    private TaskDeferral()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid CleaningTaskId { get; private set; }

    public RoomId RoomId { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public UserId? DeferredBy { get; private set; }

    public DateTimeOffset DeferredAt { get; private set; }

    public static TaskDeferral Record(TenantId tenantId, PropertyId propertyId, Guid taskId, RoomId roomId, string reason, UserId? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        CleaningTaskId = taskId,
        RoomId = roomId,
        Reason = reason,
        DeferredBy = by,
        DeferredAt = now,
    };
}
