using System.Text.Json;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Catalog;

/// <summary>Where a trigger field's value comes from (ADR-0035 §2).</summary>
internal enum FieldSource
{
    /// <summary>A property of the event's JSON payload.</summary>
    Payload,

    /// <summary>Computed from payload properties only (e.g. nights between two dates): as available as the payload.</summary>
    Derived,

    /// <summary>Resolved through a query contract when the rule runs; a dry-run uses its current value.</summary>
    Enrichment,
}

/// <summary>
/// A typed field of a trigger. <paramref name="InTimeline"/>: the Ops Timeline keeps what this field is read from (its
/// payload allow-list, task 2.6), so a dry-run can use it.
/// </summary>
internal sealed record TriggerField(string Name, FieldType Type, FieldSource Source, bool InTimeline, IReadOnlyList<string>? Values = null)
{
    /// <summary>Reads the value from the payload (payload and derived fields); <see langword="null"/> when absent.</summary>
    public Func<JsonElement, object?>? Read { get; init; }
}

/// <summary>What an action can act on, taken from the triggering event.</summary>
[Flags]
internal enum Subjects
{
    None = 0,
    Room = 1,
    Stay = 2,
    Request = 4,
}

/// <summary>An automatable integration event (domain-events.md, column Auto) with its typed fields and subjects.</summary>
internal sealed record TriggerDefinition(string EventType, string Module, IReadOnlyList<TriggerField> Fields)
{
    /// <summary>Payload property holding the room id, if any.</summary>
    public string? RoomPath { get; init; }

    public string? StayPath { get; init; }

    public string? RequestPath { get; init; }

    public Subjects Provides =>
        (RoomPath is null ? Subjects.None : Subjects.Room) | (StayPath is null ? Subjects.None : Subjects.Stay) | (RequestPath is null ? Subjects.None : Subjects.Request);

    public TriggerField? Field(string name) => Fields.FirstOrDefault(field => field.Name == name);

    /// <summary>The payload and derived values of <paramref name="payload"/> (enrichment fields are added by the engine).</summary>
    public Dictionary<string, object?> ReadValues(JsonElement payload) =>
        Fields.Where(field => field.Read is not null).ToDictionary(field => field.Name, field => field.Read!(payload), StringComparer.Ordinal);

    public static Guid? Id(JsonElement payload, string? path) =>
        path is not null && payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(path, out var value) && value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var id)
            ? id
            : null;
}

/// <summary>
/// The triggers of v0.4 (ADR-0035): the whitelisted integration events (AU1) and, per event, the fields the builder offers.
/// Only this catalog knows event shapes; payload property names are the events' camelCase JSON names (outbox and timeline).
/// </summary>
internal static class TriggerCatalog
{
    public const string EnrichmentStayNight = "stay.night";
    public const string EnrichmentRequestsInCategory24h = "stay.requestsInCategory24h";

    public static readonly IReadOnlyList<string> RequestCategories =
        ["Towels", "Amenities", "Cleaning", "MaintenanceIssue", "Other", "EarlyCheckIn", "Reception", "LateCheckOut"];

    public static readonly IReadOnlyList<string> RequestChannels = ["GuestApp", "Staff", "Concierge", "Automation"];

    public static readonly IReadOnlyList<string> Departments = ["Housekeeping", "Maintenance", "FrontOffice"];

    public static readonly IReadOnlyList<string> CleaningTaskTypes = ["Departure", "Stayover", "TouchUp", "Request"];

    public static readonly IReadOnlyList<string> WorkOrderCategories = ["Hvac", "Plumbing", "Electrical", "Furniture", "Other"];

    public static readonly IReadOnlyList<string> WorkOrderPriorities = ["Low", "Normal", "High", "Urgent"];

    public static readonly IReadOnlyList<TriggerDefinition> All =
    [
        new("frontdesk.stay-checked-in", "FrontDesk", [Bool("vip"), Bool("isWalkIn"), DaysBetween("nights", "businessDate", "expectedDeparture")])
        { RoomPath = "roomId", StayPath = "stayId" },
        new("frontdesk.stay-checked-out", "FrontDesk", [Bool("early")]) { RoomPath = "roomId", StayPath = "stayId" },
        new("frontdesk.stay-extended", "FrontDesk", [DaysBetween("nightsAdded", "previousDeparture", "newDeparture")]) { RoomPath = "roomId", StayPath = "stayId" },
        new("reservations.reservation-created", "Reservations", [Bool("vip"), Enum("source", ["Direct", "Phone", "WalkIn", "Ota"]), DaysBetween("nights", "arrival", "departure")]),
        new("reservations.inventory-conflict-detected", "Reservations", [Enum("reason", ["PhysicalCountReduced", "RoomOutOfOrder", "RoomOutOfService"])]) { RoomPath = "roomId" },
        new(
            "housekeeping.cleaning-task-created",
            "Housekeeping",
            [Enum("type", CleaningTaskTypes), Number("priority"), Present("fromRequest", "sourceRequestId"), new(EnrichmentStayNight, FieldType.Number, FieldSource.Enrichment, InTimeline: false)])
        { RoomPath = "roomId", RequestPath = "sourceRequestId" },
        new("maintenance.work-order-created", "Maintenance", [Enum("category", WorkOrderCategories), Enum("priority", WorkOrderPriorities), Present("fromRequest", "sourceRequestId")])
        { RoomPath = "roomId", RequestPath = "sourceRequestId" },
        new("maintenance.room-operational-status-changed", "Maintenance", [Enum("state", ["OutOfOrder", "OutOfService", "InService"]), Missing("openEnded", "to")]) { RoomPath = "roomId" },
        new(
            "guestservices.service-request-created",
            "GuestServices",
            [Enum("category", RequestCategories), Enum("channel", RequestChannels), new(EnrichmentRequestsInCategory24h, FieldType.Number, FieldSource.Enrichment, InTimeline: false)])
        { RoomPath = "roomId", StayPath = "stayId", RequestPath = "requestId" },
        new("guestservices.sla-breached", "GuestServices", [Enum("category", RequestCategories), Number("minutesLate")]) { RequestPath = "requestId" },
        new("guestservices.request-escalated", "GuestServices", [Number("level"), Enum("department", Departments), Enum("category", RequestCategories)])
        { RoomPath = "roomId", RequestPath = "requestId" },
        new("guestservices.room-privacy-changed", "GuestServices", [Enum("state", ["None", "DoNotDisturb", "MakeUpRoom"])]) { RoomPath = "roomId", StayPath = "stayId" },
        new("guestservices.recovery-case-opened", "GuestServices", [Number("riskScore")]) { RoomPath = "roomId", StayPath = "stayId" },
        new("dining.stock-low", "Dining", [Number("quantity"), Number("threshold")]),
        new("dining.order-cancelled", "Dining", [Bool("unbilledLoss"), Bool("afterCharge")]) { StayPath = "stayId" },
    ];

    private static readonly Dictionary<string, TriggerDefinition> _byType = All.ToDictionary(trigger => trigger.EventType, StringComparer.Ordinal);

    public static TriggerDefinition? Find(string eventType) => _byType.GetValueOrDefault(eventType);

    private static TriggerField Bool(string name) => new(name, FieldType.Boolean, FieldSource.Payload, InTimeline: true)
    {
        Read = payload => Property(payload, name) is { } value && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null,
    };

    private static TriggerField Number(string name) => new(name, FieldType.Number, FieldSource.Payload, InTimeline: true)
    {
        Read = payload => Property(payload, name) is { ValueKind: JsonValueKind.Number } value ? value.GetDecimal() : null,
    };

    private static TriggerField Enum(string name, IReadOnlyList<string> values) => new(name, FieldType.Enum, FieldSource.Payload, InTimeline: true, values)
    {
        Read = payload => Property(payload, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null,
    };

    /// <summary>True when <paramref name="path"/> holds a value (e.g. the task came from a guest request).</summary>
    private static TriggerField Present(string name, string path) => new(name, FieldType.Boolean, FieldSource.Derived, InTimeline: true)
    {
        Read = payload => payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(path, out var value) && value.ValueKind != JsonValueKind.Null,
    };

    /// <summary>True when <paramref name="path"/> is null or absent (e.g. an out-of-service period without an end).</summary>
    private static TriggerField Missing(string name, string path) => new(name, FieldType.Boolean, FieldSource.Derived, InTimeline: true)
    {
        Read = payload => payload.ValueKind == JsonValueKind.Object && (!payload.TryGetProperty(path, out var value) || value.ValueKind == JsonValueKind.Null),
    };

    /// <summary>Whole days from the date in <paramref name="from"/> to the date in <paramref name="to"/>.</summary>
    private static TriggerField DaysBetween(string name, string from, string to) => new(name, FieldType.Number, FieldSource.Derived, InTimeline: true)
    {
        Read = payload => Date(payload, from) is { } start && Date(payload, to) is { } end ? (decimal)(end.DayNumber - start.DayNumber) : null,
    };

    private static JsonElement? Property(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static DateOnly? Date(JsonElement payload, string name) =>
        Property(payload, name) is { ValueKind: JsonValueKind.String } value && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", out var date) ? date : null;
}
