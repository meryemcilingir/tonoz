using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Catalog;

/// <summary>A parameter of an action: an enum (one of <paramref name="Values"/>) or a short text.</summary>
internal sealed record ActionParameter(string Name, FieldType Type, bool Required, IReadOnlyList<string>? Values = null, int MaxLength = 200);

/// <summary>
/// An event an action can cause, directly or through a known downstream chain, with the fields it is known to have (for the
/// static loop check, AU8). Unknown fields may have any value.
/// </summary>
internal sealed record CausedEvent(string EventType, IReadOnlyDictionary<string, object> Known);

/// <summary>
/// A whitelisted action (AU1, ADR-0035 §2): the module command it runs, the permission a person needs to do the same thing
/// (AU6 at save, AU9 before each run), the subject it needs from the event and the events it can cause.
/// </summary>
internal sealed record ActionDefinition(string Type, string Permission, Subjects Needs, IReadOnlyList<ActionParameter> Parameters)
{
    /// <summary>The events this action can cause with the given (valid) parameters.</summary>
    public Func<IReadOnlyDictionary<string, string>, IReadOnlyList<CausedEvent>> Causes { get; init; } = _ => [];

    public ActionParameter? Parameter(string name) => Parameters.FirstOrDefault(parameter => parameter.Name == name);
}

/// <summary>The actions of v0.4. <c>add-guest-tag</c> and <c>post-handover-note</c> are not offered (ADR-0035 §2).</summary>
internal static class ActionCatalog
{
    public const string Notify = "notify";
    public const string CreateServiceRequest = "create-service-request";
    public const string CreateHousekeepingTask = "create-hk-task";
    public const string CreateWorkOrder = "create-work-order";
    public const string SetRequestPriority = "set-request-priority";

    /// <summary>Who a notification goes to, by the permission that defines the group (owner, 2026-12-15: recipients by permission).</summary>
    public static readonly IReadOnlyDictionary<string, string> Audiences = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["FrontOffice"] = Permissions.Stays.CheckIn,
        ["Housekeeping"] = Permissions.Housekeeping.TasksAssign,
        ["Maintenance"] = Permissions.WorkOrders.Assign,
        ["FoodAndBeverage"] = Permissions.Menu.Manage,
        ["Management"] = Permissions.Automations.Manage,
    };

    /// <summary>Request categories an automation may create (the staff and guest categories; not the concierge's own).</summary>
    public static readonly IReadOnlyList<string> RequestCategories = ["Towels", "Amenities", "Cleaning", "MaintenanceIssue", "Other"];

    public static readonly IReadOnlyList<ActionDefinition> All =
    [
        new(Notify, Permissions.Handover.Write, Subjects.None, [new("audience", FieldType.Enum, Required: true, [.. Audiences.Keys]), new("message", FieldType.String, Required: true)]),
        new(
            CreateServiceRequest,
            Permissions.Requests.Create,
            Subjects.Room,
            [new("category", FieldType.Enum, Required: true, RequestCategories), new("note", FieldType.String, Required: false)])
        {
            Causes = parameters => RequestCauses(parameters.GetValueOrDefault("category") ?? string.Empty),
        },
        new(CreateHousekeepingTask, Permissions.Housekeeping.TasksAssign, Subjects.Room, [new("note", FieldType.String, Required: true)])
        {
            Causes = _ => [Caused("housekeeping.cleaning-task-created", ("type", "TouchUp"), ("fromRequest", false))],
        },
        new(
            CreateWorkOrder,
            Permissions.WorkOrders.Create,
            Subjects.Room,
            [
                new("category", FieldType.Enum, Required: true, TriggerCatalog.WorkOrderCategories),
                new("priority", FieldType.Enum, Required: true, TriggerCatalog.WorkOrderPriorities),
                new("note", FieldType.String, Required: true),
            ])
        {
            Causes = parameters =>
                [Caused("maintenance.work-order-created", ("category", parameters["category"]), ("priority", parameters["priority"]), ("fromRequest", false))],
        },
        new(SetRequestPriority, Permissions.Requests.Manage, Subjects.Request, [new("priority", FieldType.Enum, Required: true, ["High", "Urgent"])]),
    ];

    private static readonly Dictionary<string, ActionDefinition> _byType = All.ToDictionary(action => action.Type, StringComparer.Ordinal);

    public static ActionDefinition? Find(string type) => _byType.GetValueOrDefault(type);

    /// <summary>
    /// A request is created on the channel <c>Automation</c>, routed to its department (S6) — a cleaning task or a work order
    /// — and may later breach its SLA and escalate (S2, S3).
    /// </summary>
    private static List<CausedEvent> RequestCauses(string category)
    {
        var causes = new List<CausedEvent>
        {
            Caused("guestservices.service-request-created", ("category", category), ("channel", "Automation")),
            Caused("guestservices.sla-breached", ("category", category)),
            Caused("guestservices.request-escalated", ("category", category)),
        };
        if (category is "Towels" or "Amenities" or "Cleaning")
        {
            causes.Add(Caused("housekeeping.cleaning-task-created", ("type", "Request"), ("fromRequest", true)));
        }
        else if (category == "MaintenanceIssue")
        {
            causes.Add(Caused("maintenance.work-order-created", ("fromRequest", true)));
        }

        return causes;
    }

    private static CausedEvent Caused(string eventType, params (string Field, object Value)[] known) =>
        new(eventType, known.ToDictionary(pair => pair.Field, pair => pair.Value, StringComparer.Ordinal));
}
