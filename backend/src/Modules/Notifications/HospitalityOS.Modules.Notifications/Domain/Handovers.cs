using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Notifications.Domain;

/// <summary>What a shift hands over (task 3.9): the four kinds of unfinished work other modules report by event.</summary>
internal enum OpenItemKind
{
    /// <summary>A guest request not completed or cancelled (GuestServices).</summary>
    Request,

    /// <summary>A room-service order not delivered, rejected or cancelled (Dining).</summary>
    Order,

    /// <summary>A charge or credit after check-out not settled, written off or cancelled (Billing, B7).</summary>
    LateCharge,

    /// <summary>A work order not completed (Maintenance).</summary>
    WorkOrder,
}

/// <summary>
/// One piece of unfinished work, kept from other modules' events (task 3.9, ADR-0031) — a read model, never the truth:
/// the owning module decides. Opened by the creating event, closed by the finishing one, opened again by a reopen. Holds
/// no personal data: the room number, a category or priority, an amount — never a guest's name or text.
/// </summary>
internal sealed class OpenItem
{
    private OpenItem()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public OpenItemKind Kind { get; private set; }

    public Guid SourceId { get; private set; }

    public string? RoomNumber { get; private set; }

    /// <summary>A category, priority or status in English enum form (<c>Towels</c>, <c>Urgent</c>): screens translate it.</summary>
    public string? Detail { get; private set; }

    public decimal? Amount { get; private set; }

    public string? Currency { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public static OpenItem Open(TenantId tenantId, PropertyId propertyId, OpenItemKind kind, Guid sourceId, string? roomNumber, string? detail, decimal? amount, string? currency, DateTimeOffset openedAt) => new()
    {
        Id = Guid.CreateVersion7(openedAt),
        TenantId = tenantId,
        PropertyId = propertyId,
        Kind = kind,
        SourceId = sourceId,
        RoomNumber = string.IsNullOrEmpty(roomNumber) ? null : roomNumber,
        Detail = detail,
        Amount = amount,
        Currency = currency,
        OpenedAt = openedAt,
    };

    public void Close(DateTimeOffset at) => ClosedAt ??= at;

    public void Reopen() => ClosedAt = null;
}

internal enum HandoverShift
{
    Morning,
    Evening,
    Night,
}

/// <summary>
/// A shift handover (task 3.9, ADR-0031): the outgoing shift's note and a snapshot of the open items when it was
/// prepared; approved once by someone else holding <c>handover.approve</c>. Audited (who prepared, who approved, when).
/// </summary>
[Audited]
internal sealed class Handover
{
    public const int NoteMaxLength = 2000;

    private Handover()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public HandoverShift Shift { get; private set; }

    public string? Note { get; private set; }

    public UserId PreparedBy { get; private set; }

    public DateTimeOffset PreparedAt { get; private set; }

    public UserId? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: two approvals at the same moment — the second fails.</summary>
    public uint RowVersion { get; private set; }

    public bool IsApproved => ApprovedAt is not null;

    public static Handover Prepare(TenantId tenantId, PropertyId propertyId, HandoverShift shift, string? note, UserId by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        Shift = shift,
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        PreparedBy = by,
        PreparedAt = now,
    };

    public void Approve(UserId by, DateTimeOffset now)
    {
        if (IsApproved)
        {
            throw new InvalidOperationException("A handover is approved once.");
        }

        ApprovedBy = by;
        ApprovedAt = now;
    }
}

/// <summary>An open item as it stood when the handover was prepared (a copy: the handover reads the same later).</summary>
internal sealed class HandoverItem
{
    private HandoverItem()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid HandoverId { get; private set; }

    public OpenItemKind Kind { get; private set; }

    public Guid SourceId { get; private set; }

    public string? RoomNumber { get; private set; }

    public string? Detail { get; private set; }

    public decimal? Amount { get; private set; }

    public string? Currency { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public static HandoverItem From(Handover handover, OpenItem item) => new()
    {
        Id = Guid.CreateVersion7(handover.PreparedAt),
        TenantId = handover.TenantId,
        PropertyId = handover.PropertyId,
        HandoverId = handover.Id,
        Kind = item.Kind,
        SourceId = item.SourceId,
        RoomNumber = item.RoomNumber,
        Detail = item.Detail,
        Amount = item.Amount,
        Currency = item.Currency,
        OpenedAt = item.OpenedAt,
    };
}
