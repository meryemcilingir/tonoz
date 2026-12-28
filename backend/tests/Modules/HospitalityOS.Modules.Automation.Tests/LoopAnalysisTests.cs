using System.Text.Json;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>Task 5.1, AU8: the static loop check — self-triggering rules and cycles between rules are found before saving.</summary>
public sealed class LoopAnalysisTests
{
    [Fact]
    public void AU8_a_rule_whose_action_causes_its_own_trigger_triggers_itself()
    {
        var rule = Rule("maintenance.work-order-created", null, """[{"type":"create-work-order","params":{"category":"Hvac","priority":"High","note":"Check"}}]""");
        Assert.True(LoopAnalysis.TriggersItself(rule));
    }

    [Fact]
    public void AU8_known_values_of_the_caused_event_can_rule_a_self_trigger_out()
    {
        // The linen change task is a TouchUp; the rule only starts on Stayover tasks.
        var linen = Rule(
            "housekeeping.cleaning-task-created",
            """{"all":[{"field":"type","op":"eq","value":"Stayover"}]}""",
            """[{"type":"create-hk-task","params":{"note":"Linen"}}]""");
        Assert.False(LoopAnalysis.TriggersItself(linen));

        // Without that condition, or with an "any" that a TouchUp can satisfy, it would.
        Assert.True(LoopAnalysis.TriggersItself(Rule("housekeeping.cleaning-task-created", null, """[{"type":"create-hk-task","params":{"note":"Linen"}}]""")));
        Assert.True(LoopAnalysis.TriggersItself(Rule(
            "housekeeping.cleaning-task-created",
            """{"any":[{"field":"type","op":"eq","value":"Stayover"},{"field":"priority","op":"gt","value":1}]}""",
            """[{"type":"create-hk-task","params":{"note":"Linen"}}]""")));
    }

    [Fact]
    public void AU8_a_request_counts_as_the_task_or_work_order_it_is_routed_to_and_as_its_later_escalation()
    {
        var onBreach = Rule("guestservices.request-escalated", null, """[{"type":"create-service-request","params":{"category":"Towels"}}]""");
        Assert.True(LoopAnalysis.TriggersItself(onBreach));

        var towelsOnTask = Rule("housekeeping.cleaning-task-created", null, """[{"type":"create-service-request","params":{"category":"Towels"}}]""");
        Assert.True(LoopAnalysis.TriggersItself(towelsOnTask));

        var fixOnTask = Rule("housekeeping.cleaning-task-created", null, """[{"type":"create-service-request","params":{"category":"Other"}}]""");
        Assert.False(LoopAnalysis.TriggersItself(fixOnTask)); // "Other" goes to the front office: no task
    }

    [Fact]
    public void AU8_two_rules_that_trigger_each_other_form_a_cycle_and_the_other_rule_is_named()
    {
        var a = Node("A: task → work order", "housekeeping.cleaning-task-created", null, """[{"type":"create-work-order","params":{"category":"Other","priority":"Low","note":"x"}}]""");
        var b = Node("B: work order → task", "maintenance.work-order-created", null, """[{"type":"create-hk-task","params":{"note":"x"}}]""");
        var unrelated = Node("C: stock", "dining.stock-low", null, """[{"type":"notify","params":{"audience":"FoodAndBeverage","message":"x"}}]""");

        Assert.Equal([b.Id], LoopAnalysis.FindCycle(a, [b, unrelated]).Select(node => node.Id));
        Assert.Empty(LoopAnalysis.FindCycle(a, [unrelated]));
    }

    [Fact]
    public void AU8_a_three_rule_cycle_is_found_with_its_path()
    {
        var a = Node("A", "frontdesk.stay-checked-in", null, """[{"type":"create-service-request","params":{"category":"MaintenanceIssue"}}]""");
        var b = Node("B", "maintenance.work-order-created", """{"all":[{"field":"fromRequest","op":"isTrue"}]}""", """[{"type":"create-hk-task","params":{"note":"x"}}]""");
        var c = Node("C", "housekeeping.cleaning-task-created", null, """[{"type":"create-service-request","params":{"category":"MaintenanceIssue"}}]""");
        // A → (request routed to Maintenance) → B → (task) → C → (request) → B …: C and B form a cycle; A only leads into it.
        Assert.Equal(["B"], LoopAnalysis.FindCycle(c, [a, b]).Select(node => node.Name));
        Assert.Empty(LoopAnalysis.FindCycle(a, [b, c])); // A is never triggered again

        // B's condition rules out work orders the automation creates itself (fromRequest = false).
        var direct = Node("D", "housekeeping.cleaning-task-created", null, """[{"type":"create-work-order","params":{"category":"Other","priority":"Low","note":"x"}}]""");
        Assert.Empty(LoopAnalysis.FindCycle(direct, [b]));
    }

    [Fact]
    public void Templates_are_valid_none_triggers_itself_and_together_they_form_no_cycle()
    {
        var nodes = RuleTemplates.All.Select(template => Node(template.Key, template.Trigger, template.Conditions, template.Actions)).ToList();
        foreach (var node in nodes)
        {
            Assert.False(LoopAnalysis.TriggersItself(node.Definition), node.Name);
            Assert.Empty(LoopAnalysis.FindCycle(node, [.. nodes.Where(other => other.Id != node.Id)]));
        }

        Assert.Equal(6, nodes.Count);
        Assert.Equal(nodes.Count, nodes.Select(node => node.Name).Distinct().Count());
    }

    private static RuleNode Node(string name, string trigger, string? conditions, string actions) => new(Guid.NewGuid(), name, Rule(trigger, conditions, actions));

    private static RuleDefinition Rule(string trigger, string? conditions, string actions)
    {
        using var conditionsDocument = conditions is null ? null : JsonDocument.Parse(conditions);
        using var actionsDocument = JsonDocument.Parse(actions);
        var result = RuleReader.Read(trigger, conditionsDocument?.RootElement.Clone(), actionsDocument.RootElement.Clone());
        Assert.True(result.IsSuccess, result.IsFailure ? string.Join("; ", result.Error.FieldErrors.Select(pair => $"{pair.Key}: {string.Join(",", pair.Value)}")) : null);
        return result.Value;
    }
}
