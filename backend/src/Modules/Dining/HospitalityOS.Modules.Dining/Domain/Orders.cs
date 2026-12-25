using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Dining.Domain;

/// <summary>D4: Placed → Accepted/Rejected → Preparing → Ready → PickedUp → Delivered; Cancelled.</summary>
internal enum OrderStatus
{
    Placed,
    Accepted,
    Rejected,
    Preparing,
    Ready,
    PickedUp,
    Delivered,
    Cancelled,
}

internal enum OrderChannel
{
    GuestApp,
    Concierge,
    Staff,
}

/// <summary>Why an order ended without being delivered.</summary>
internal enum OrderEndReason
{
    /// <summary>The kitchen rejected it.</summary>
    Kitchen,

    /// <summary>Nobody accepted it within the outlet's timeout (ADR-0027 §1).</summary>
    NotAccepted,

    /// <summary>The guest cancelled it before it was accepted.</summary>
    Guest,

    /// <summary>Staff cancelled it before preparation started.</summary>
    Staff,

    /// <summary>The guest checked out before it was delivered (ADR-0027 §5).</summary>
    GuestDeparted,

    /// <summary>Delivered, then cancelled by the F&amp;B manager (a complaint): the room charge is reversed (D3, task 3.5).</summary>
    AfterDelivery,
}

/// <summary>
/// A room-service order. Lines carry the unit price and name as they were when it was placed (D5); the total is computed
/// from them on the server, never taken from the client. <see cref="AllergySnapshot"/> holds the guest's food allergies
/// for the kitchen ticket (ADR-0027 §2) — no name, cleared 30 days after the order ended or at the guest's erasure.
/// </summary>
internal sealed class Order
{
    public const int NotesMaxLength = 300;

    private Order()
    {
        Total = Money.Zero("EUR");
        Language = "en";
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid OutletId { get; private set; }

    public Guid? StayId { get; private set; }

    public Guid? RoomId { get; private set; }

    public string? RoomNumber { get; private set; }

    /// <summary>The stay's reservation, for the guest's erasure (<c>guests.guest-data-erased</c> names reservations).</summary>
    public Guid? ReservationId { get; private set; }

    public OrderStatus Status { get; private set; }

    public OrderChannel Channel { get; private set; }

    public Money Total { get; private set; }

    /// <summary>The business date the order was placed on (ADR-0027 §4).</summary>
    public DateOnly BusinessDate { get; private set; }

    public string Language { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>JSON <c>{ allergies: [{ allergen, text }], dietary: [..] }</c>; null when the guest has none or it was cleared.</summary>
    public string? AllergySnapshot { get; private set; }

    public DateTimeOffset? AllergySnapshotClearedAt { get; private set; }

    public bool ChargeToRoom { get; private set; }

    public Guid? SourceRequestId { get; private set; }

    public UserId? PlacedBy { get; private set; }

    public DateTimeOffset PlacedAt { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public DateTimeOffset? PreparingAt { get; private set; }

    public DateTimeOffset? ReadyAt { get; private set; }

    public DateTimeOffset? PickedUpAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    /// <summary>When it ended without delivery (rejected, cancelled).</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    public OrderEndReason? EndReason { get; private set; }

    /// <summary>Cancelled after preparation started: the food is lost and not billed (ADR-0027 §5).</summary>
    public bool UnbilledLoss { get; private set; }

    /// <summary>Why a delivered order was cancelled (<see cref="OrderEndReason.AfterDelivery"/>), shown on the reversal.</summary>
    public string? EndNote { get; private set; }

    public uint RowVersion { get; private set; }

    public bool IsOpen => Status is OrderStatus.Placed or OrderStatus.Accepted or OrderStatus.Preparing or OrderStatus.Ready or OrderStatus.PickedUp;

    /// <summary>Stock goes back when the order ends before preparation started (D2).</summary>
    public bool ReturnsStock => Status is OrderStatus.Placed or OrderStatus.Accepted;

    public static Order Place(
        TenantId tenantId, PropertyId propertyId, Guid outletId, Guid? stayId, Guid? roomId, string? roomNumber, Guid? reservationId,
        OrderChannel channel, Money total, DateOnly businessDate, string language, string? notes, string? allergySnapshot, UserId? placedBy,
        DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            OutletId = outletId,
            StayId = stayId,
            RoomId = roomId,
            RoomNumber = roomNumber,
            ReservationId = reservationId,
            Status = OrderStatus.Placed,
            Channel = channel,
            Total = total,
            BusinessDate = businessDate,
            Language = language,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            AllergySnapshot = allergySnapshot,
            ChargeToRoom = stayId is not null,
            PlacedBy = placedBy,
            PlacedAt = now,
        };

    public bool Accept(DateTimeOffset now) => Move(OrderStatus.Placed, OrderStatus.Accepted, () => AcceptedAt = now);

    public bool Reject(OrderEndReason reason, DateTimeOffset now) => Move(OrderStatus.Placed, OrderStatus.Rejected, () => End(reason, now));

    public bool StartPreparing(DateTimeOffset now) => Move(OrderStatus.Accepted, OrderStatus.Preparing, () => PreparingAt = now);

    public bool MarkReady(DateTimeOffset now) => Move(OrderStatus.Preparing, OrderStatus.Ready, () => ReadyAt = now);

    public bool PickUp(DateTimeOffset now) => Move(OrderStatus.Ready, OrderStatus.PickedUp, () => PickedUpAt = now);

    public bool Deliver(DateTimeOffset now) => Move(OrderStatus.PickedUp, OrderStatus.Delivered, () => DeliveredAt = now);

    /// <summary>
    /// D4: the guest until <c>Accepted</c> (only while <c>Placed</c>), staff until <c>Preparing</c>; a check-out at any open
    /// state — after preparation started as an unbilled loss.
    /// </summary>
    public bool Cancel(OrderEndReason reason, DateTimeOffset now)
    {
        var allowed = reason switch
        {
            OrderEndReason.Guest => Status == OrderStatus.Placed,
            OrderEndReason.Staff => Status is OrderStatus.Placed or OrderStatus.Accepted,
            OrderEndReason.GuestDeparted => IsOpen,
            _ => false,
        };
        if (!allowed)
        {
            return false;
        }

        UnbilledLoss = !ReturnsStock;
        Status = OrderStatus.Cancelled;
        End(reason, now);
        return true;
    }

    /// <summary>
    /// D3 (task 3.5): a delivered order is cancelled with a reason (a complaint). The food was served, so it counts as an
    /// unbilled loss for the F&amp;B manager; Billing reverses the room charge (or records a late credit after check-out).
    /// </summary>
    public bool CancelAfterDelivery(string note, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        if (Status != OrderStatus.Delivered)
        {
            return false;
        }

        Status = OrderStatus.Cancelled;
        UnbilledLoss = true;
        EndNote = note.Trim();
        End(OrderEndReason.AfterDelivery, now);
        return true;
    }

    /// <summary>Retention and erasure (ADR-0027 §2): the allergies leave the order; the rest of it stays for accounting.</summary>
    public bool ClearAllergySnapshot(DateTimeOffset now)
    {
        if (AllergySnapshot is null)
        {
            return false;
        }

        AllergySnapshot = null;
        AllergySnapshotClearedAt = now;
        return true;
    }

    private void End(OrderEndReason reason, DateTimeOffset now)
    {
        EndReason = reason;
        ClosedAt = now;
    }

    private bool Move(OrderStatus from, OrderStatus to, Action stamp)
    {
        if (Status != from)
        {
            return false;
        }

        Status = to;
        stamp();
        return true;
    }
}

/// <summary>One line of an order: what was ordered, at the price and name it had then (D5).</summary>
internal sealed class OrderLine
{
    public const int NotesMaxLength = 200;

    private OrderLine()
    {
        Name = string.Empty;
        UnitPrice = Money.Zero("EUR");
        Allergens = [];
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid OrderId { get; private set; }

    public int LineNumber { get; private set; }

    public Guid MenuItemId { get; private set; }

    /// <summary>The item's name in the guest's language when ordered.</summary>
    public string Name { get; private set; }

    public Money UnitPrice { get; private set; }

    public int Quantity { get; private set; }

    public string? Notes { get; private set; }

    public PrepStation Station { get; private set; }

    public string[] Allergens { get; private set; }

    /// <summary>The stock item reserved for this line (D2), to return it.</summary>
    public Guid? StockItemId { get; private set; }

    public static OrderLine Create(TenantId tenantId, Guid orderId, int lineNumber, MenuItem item, string name, int quantity, string? notes, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        OrderId = orderId,
        LineNumber = lineNumber,
        MenuItemId = item.Id,
        Name = name,
        UnitPrice = item.Price,
        Quantity = quantity,
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        Station = item.Station,
        Allergens = item.Allergens,
        StockItemId = item.StockItemId,
    };
}

internal enum TicketStatus
{
    New,
    Preparing,
    Ready,

    /// <summary>The order ended (rejected, cancelled) before the ticket was ready.</summary>
    Void,
}

/// <summary>
/// What one station prepares for an order (KDS). The order is <c>Preparing</c> once any of its tickets started and
/// <c>Ready</c> when all are ready.
/// </summary>
internal sealed class KitchenTicket
{
    private KitchenTicket()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid OrderId { get; private set; }

    public PrepStation Station { get; private set; }

    public TicketStatus Status { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? ReadyAt { get; private set; }

    public uint RowVersion { get; private set; }

    public static KitchenTicket Open(TenantId tenantId, PropertyId propertyId, Guid orderId, PrepStation station, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        OrderId = orderId,
        Station = station,
        Status = TicketStatus.New,
    };

    public bool Start(DateTimeOffset now)
    {
        if (Status != TicketStatus.New)
        {
            return false;
        }

        Status = TicketStatus.Preparing;
        StartedAt = now;
        return true;
    }

    public bool MarkReady(DateTimeOffset now)
    {
        if (Status != TicketStatus.Preparing)
        {
            return false;
        }

        Status = TicketStatus.Ready;
        ReadyAt = now;
        return true;
    }

    public void Void()
    {
        if (Status != TicketStatus.Ready)
        {
            Status = TicketStatus.Void;
        }
    }
}
