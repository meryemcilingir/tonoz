using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Insights.Domain;

// Read models of the Live Room Board (entities.md: RoomBoardEntry), fed only by integration events (ADR-0005: four
// dimensions, each owned elsewhere). They hold plain ids — Insights uses no other module's types (no sync dependency).

/// <summary>One room on the board: structure (PropertySetup), occupancy (FrontDesk), cleanliness (Housekeeping), privacy (GuestServices).</summary>
internal sealed class BoardRoom
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public Guid RoomId { get; set; }

    /// <summary>Null while only a dimension event was seen, before <c>property.room-changed</c>.</summary>
    public string? Number { get; set; }

    public int? Floor { get; set; }

    public Guid? RoomTypeId { get; set; }

    public bool IsActive { get; set; } = true;

    public string Occupancy { get; set; } = "Vacant";

    public Guid? StayId { get; set; }

    /// <summary>Null while Housekeeping published nothing for the room.</summary>
    public string? Cleanliness { get; set; }

    /// <summary>Dimension 4, privacy (GuestServices, task 3.3): <c>None</c>, <c>DoNotDisturb</c>, <c>MakeUpRoom</c>.</summary>
    public string Privacy { get; set; } = "None";

    /// <summary>The board sequence of the room's last change (realtime.md §4).</summary>
    public long Sequence { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class BoardRoomType
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public Guid RoomTypeId { get; set; }

    public string Code { get; set; } = string.Empty;
}

/// <summary>An in-house stay: VIP flag and expected departure (DepartureToday).</summary>
internal sealed class BoardStay
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public Guid StayId { get; set; }

    public Guid LineId { get; set; }

    public Guid RoomId { get; set; }

    public bool Vip { get; set; }

    public DateOnly ExpectedDeparture { get; set; }
}

/// <summary>A reservation line's room segment before check-in (ArrivalToday, conflicts).</summary>
internal sealed class BoardArrival
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public Guid LineId { get; set; }

    public Guid ReservationId { get; set; }

    public Guid RoomId { get; set; }

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    /// <summary>The booker's ETA in the property's local time (task 2.2), null when unknown.</summary>
    public TimeOnly? ExpectedArrivalTime { get; set; }
}

/// <summary>An out-of-order / out-of-service period (Maintenance), <c>[From, To)</c>, <c>To</c> null = open-ended.</summary>
internal sealed class BoardPeriod
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public Guid PeriodId { get; set; }

    public Guid RoomId { get; set; }

    public string State { get; set; } = string.Empty;

    public DateOnly From { get; set; }

    public DateOnly? To { get; set; }

    public bool Covers(DateOnly date) => From <= date && (To is null || date < To);

    public bool Overlaps(DateOnly from, DateOnly to) => From < to && (To is null || (from < To && From < To));
}

/// <summary>The property's time zone (from <c>property.settings-changed</c>): its local date until the business date is known.</summary>
internal sealed class InsightsProperty
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public string TimeZoneId { get; set; } = string.Empty;
}

/// <summary>Insights' copy of FrontDesk's business date (arrivals/departures "today", operational state).</summary>
internal sealed class InsightsBusinessDate
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public DateOnly Date { get; set; }
}

/// <summary>The board's own monotonic sequence per property (realtime.md §4: not the outbox sequence).</summary>
internal sealed class BoardSequence
{
    public TenantId TenantId { get; set; }

    public PropertyId PropertyId { get; set; }

    public long Value { get; set; }
}
