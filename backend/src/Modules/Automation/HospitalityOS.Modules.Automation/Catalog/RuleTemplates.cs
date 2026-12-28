namespace HospitalityOS.Modules.Automation.Catalog;

/// <summary>
/// A shipped template (automation-engine.md §5, ADR-0035 §10): saved as an ordinary rule in one click and editable. The
/// screens show its name and description from <c>automations.templates.&lt;key&gt;</c> in the user's language.
/// </summary>
internal sealed record RuleTemplate(string Key, string Name, string Trigger, string? Conditions, string Actions);

internal static class RuleTemplates
{
    public static readonly IReadOnlyList<RuleTemplate> All =
    [
        new(
            "vip-arrival-amenities",
            "VIP check-in → welcome amenities",
            "frontdesk.stay-checked-in",
            """{"all":[{"field":"vip","op":"isTrue"}]}""",
            """[{"type":"create-service-request","params":{"category":"Amenities","note":"VIP welcome amenities"}}]"""),
        new(
            "sla-breach-notify-supervisor",
            "Housekeeping request late → notify the supervisor",
            "guestservices.sla-breached",
            """{"all":[{"field":"category","op":"in","value":["Towels","Amenities","Cleaning"]}]}""",
            """[{"type":"notify","params":{"audience":"Housekeeping","message":"A guest request passed its time limit."}}]"""),
        new(
            "long-stay-linen-change",
            "Long stay, night 3 → linen change",
            "housekeeping.cleaning-task-created",
            """{"all":[{"field":"type","op":"eq","value":"Stayover"},{"field":"stay.night","op":"eq","value":3}]}""",
            """[{"type":"create-hk-task","params":{"note":"Linen change (night 3)"}}]"""),
        new(
            "repeat-request-priority",
            "Second request of the same kind in 24 h → priority High",
            "guestservices.service-request-created",
            """{"all":[{"field":"stay.requestsInCategory24h","op":"gte","value":2},{"field":"channel","op":"neq","value":"Automation"}]}""",
            """[{"type":"set-request-priority","params":{"priority":"High"}},{"type":"notify","params":{"audience":"FrontOffice","message":"Repeated guest request: please check on the guest."}}]"""),
        new(
            "room-out-of-order-notify",
            "Room out of order → notify the front office",
            "maintenance.room-operational-status-changed",
            """{"all":[{"field":"state","op":"eq","value":"OutOfOrder"}]}""",
            """[{"type":"notify","params":{"audience":"FrontOffice","message":"A room is out of order: check its arrivals."}}]"""),
        new(
            "low-stock-notify",
            "Low stock → notify food and beverage",
            "dining.stock-low",
            null,
            """[{"type":"notify","params":{"audience":"FoodAndBeverage","message":"A stock item is running low."}}]"""),
    ];

    public static RuleTemplate? Find(string key) => All.FirstOrDefault(template => template.Key == key);
}
