using System.Text.Json;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>Task 5.1, AU1: the validator accepts only what the catalogs allow and names the path of every problem.</summary>
public sealed class RuleReaderTests
{
    private const string Notify = """[{"type":"notify","params":{"audience":"Housekeeping","message":"Check the room"}}]""";

    [Fact]
    public void AU1_a_valid_rule_is_read_with_typed_values_and_normalised()
    {
        var rule = Read(
            "guestservices.sla-breached",
            """{"all":[{"field":"category","op":"in","value":["Towels","Amenities"]},{"any":[{"field":"minutesLate","op":"between","value":[10,60]},{"field":"minutesLate","op":"gt","value":120.5}]}]}""",
            """[{"type":"set-request-priority","params":{"priority":"Urgent"},"stopOnFailure":true},{"type":"notify","params":{"audience":"Management","message":"  Late  "}}]""");

        Assert.True(rule.IsSuccess);
        var group = Assert.IsType<ConditionGroup>(rule.Value.Conditions);
        Assert.True(group.All);
        Assert.Equal([10m, 60m], Assert.IsType<Comparison>(Assert.IsType<ConditionGroup>(group.Items[1]).Items[0]).Operands);
        Assert.True(rule.Value.Actions[0].StopOnFailure);
        Assert.Equal("Late", rule.Value.Actions[1].Parameters["message"]); // trimmed
        Assert.Equal(
            """{"all":[{"field":"category","op":"in","value":["Towels","Amenities"]},{"any":[{"field":"minutesLate","op":"between","value":[10,60]},{"field":"minutesLate","op":"gt","value":120.5}]}]}""",
            rule.Value.ConditionsJson()!.ToJsonString());
    }

    [Fact]
    public void A_rule_without_conditions_is_valid()
    {
        Assert.True(Read("dining.stock-low", null, Notify).IsSuccess);
        Assert.True(Read("dining.stock-low", """{"all":[]}""", Notify).IsSuccess);
    }

    [Theory]
    [InlineData("unknown.event", null, "trigger")]
    [InlineData("frontdesk.room-charge-due", null, "trigger")] // a real event that is not automatable
    [InlineData("automation.rule-executed", null, "trigger")] // AU2: never a trigger
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"guestName","op":"eq","value":"x"}]}""", "conditions.all[0].field")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"minutesLate","op":"contains","value":"1"}]}""", "conditions.all[0].op")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"minutesLate","op":"gt","value":"ten"}]}""", "conditions.all[0].value")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"category","op":"eq","value":"Pizza"}]}""", "conditions.all[0].value")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"minutesLate","op":"between","value":[60,10]}]}""", "conditions.all[0].value")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"minutesLate","op":"between","value":[10]}]}""", "conditions.all[0].value")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"minutesLate","op":"eq"}]}""", "conditions.all[0].value")]
    [InlineData("frontdesk.stay-checked-in", """{"all":[{"field":"vip","op":"isTrue","value":true}]}""", "conditions.all[0].value")]
    [InlineData("guestservices.sla-breached", """{"all":[{"field":"minutesLate","op":"eq","value":1,"script":"x"}]}""", "conditions.all[0]")]
    [InlineData("guestservices.sla-breached", """{"none":[]}""", "conditions")]
    [InlineData("guestservices.sla-breached", """{"all":[{"any":[{"all":[{"field":"minutesLate","op":"gt","value":1}]}]}]}""", "conditions.all[0].any[0]")]
    public void AU1_invalid_conditions_are_refused_with_the_path_of_the_problem(string trigger, string? conditions, string path)
    {
        var error = Assert.Single(new[] { Read(trigger, conditions, Notify) }, result => result.IsFailure).Error;
        Assert.Equal(RuleReader.InvalidRuleCode, error.Code);
        Assert.Contains(path, error.FieldErrors.Keys);
    }

    [Fact]
    public void At_most_ten_comparisons()
    {
        var comparisons = string.Join(",", Enumerable.Repeat("""{"field":"minutesLate","op":"gt","value":1}""", 11));
        Assert.Contains("conditions", Read("guestservices.sla-breached", $$"""{"all":[{{comparisons}}]}""", Notify).Error.FieldErrors.Keys);
    }

    [Theory]
    [InlineData("[]", "actions")]
    [InlineData("""[{"type":"run-sql","params":{}}]""", "actions[0].type")]
    [InlineData("""[{"type":"set-request-priority","params":{"priority":"High"}}]""", "actions[0].type")] // a check-in has no request
    [InlineData("""[{"type":"notify","params":{"audience":"Everyone","message":"x"}}]""", "actions[0].params.audience")]
    [InlineData("""[{"type":"notify","params":{"audience":"Housekeeping"}}]""", "actions[0].params.message")]
    [InlineData("""[{"type":"notify","params":{"audience":"Housekeeping","message":"x","recipientId":"u"}}]""", "actions[0].params.recipientId")]
    [InlineData("""[{"type":"create-hk-task","params":{"note":"   "}}]""", "actions[0].params.note")]
    public void AU1_invalid_actions_are_refused(string actions, string path)
    {
        var result = Read("frontdesk.stay-checked-in", null, actions);
        Assert.True(result.IsFailure);
        Assert.Contains(path, result.Error.FieldErrors.Keys);
    }

    [Fact]
    public void At_most_five_actions_and_texts_at_most_two_hundred_characters()
    {
        var six = "[" + string.Join(",", Enumerable.Repeat("""{"type":"notify","params":{"audience":"Housekeeping","message":"x"}}""", 6)) + "]";
        Assert.Contains("actions", Read("dining.stock-low", null, six).Error.FieldErrors.Keys);
        var tooLong = $$$"""[{"type":"notify","params":{"audience":"Housekeeping","message":"{{{new string('a', 201)}}}"}}]""";
        Assert.Contains("actions[0].params.message", Read("dining.stock-low", null, tooLong).Error.FieldErrors.Keys);
    }

    private static Result<RuleDefinition> Read(string trigger, string? conditions, string actions)
    {
        using var conditionsDocument = conditions is null ? null : JsonDocument.Parse(conditions);
        using var actionsDocument = JsonDocument.Parse(actions);
        return RuleReader.Read(trigger, conditionsDocument?.RootElement.Clone(), actionsDocument.RootElement.Clone());
    }
}
