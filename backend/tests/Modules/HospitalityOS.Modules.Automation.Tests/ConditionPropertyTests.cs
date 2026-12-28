using System.Text.Json;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>
/// Task 5.1: property-based checks of the evaluator with a seeded generator (no library; each seed is reproducible): random
/// conditions over a trigger's typed fields and random field values, 500 cases per property.
/// </summary>
public sealed class ConditionPropertyTests
{
    private const int Cases = 500;
    private static readonly TriggerDefinition _trigger = TriggerCatalog.Find("housekeeping.cleaning-task-created")!;

    public static TheoryData<int> Seeds => [1, 7, 42, 2026];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Evaluation_is_pure_the_same_inputs_always_give_the_same_answer(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < Cases; i++)
        {
            var condition = RandomGroup(random, depth: 1);
            var values = RandomValues(random);
            var first = ConditionEvaluator.Evaluate(condition, values);
            Assert.Equal(first, ConditionEvaluator.Evaluate(condition, new Dictionary<string, object?>(values)));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Neq_is_the_negation_of_eq_and_in_of_one_value_is_eq(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < Cases; i++)
        {
            var (field, operand) = RandomComparable(random);
            var values = RandomValues(random);
            var eq = ConditionEvaluator.Evaluate(new Comparison(field, Operators.Eq, [operand]), values);
            Assert.Equal(!eq, ConditionEvaluator.Evaluate(new Comparison(field, Operators.Neq, [operand]), values));
            Assert.Equal(eq, ConditionEvaluator.Evaluate(new Comparison(field, Operators.In, [operand]), values));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Between_is_gte_the_first_and_lte_the_second(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < Cases; i++)
        {
            var low = (decimal)random.Next(-5, 10);
            var high = low + random.Next(0, 6);
            var values = RandomValues(random);
            var between = ConditionEvaluator.Evaluate(new Comparison("priority", Operators.Between, [low, high]), values);
            var both = ConditionEvaluator.Evaluate(new ConditionGroup(All: true, [new Comparison("priority", Operators.Gte, [low]), new Comparison("priority", Operators.Lte, [high])]), values);
            Assert.Equal(both, between);
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void All_and_any_of_one_item_equal_the_item_and_any_is_not_all_of_the_negations(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < Cases; i++)
        {
            var (field, operand) = RandomComparable(random);
            var values = RandomValues(random);
            var item = new Comparison(field, Operators.Eq, [operand]);
            var expected = ConditionEvaluator.Evaluate(item, values);
            Assert.Equal(expected, ConditionEvaluator.Evaluate(new ConditionGroup(All: true, [item]), values));
            Assert.Equal(expected, ConditionEvaluator.Evaluate(new ConditionGroup(All: false, [item]), values));

            var (other, otherOperand) = RandomComparable(random);
            var second = new Comparison(other, Operators.Eq, [otherOperand]);
            var any = ConditionEvaluator.Evaluate(new ConditionGroup(All: false, [item, second]), values);
            var noneOfThem = ConditionEvaluator.Evaluate(
                new ConditionGroup(All: true, [new Comparison(field, Operators.Neq, [operand]), new Comparison(other, Operators.Neq, [otherOperand])]),
                values);
            Assert.Equal(!any, noneOfThem); // De Morgan
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Stored_form_round_trips_a_saved_rule_evaluates_exactly_like_the_one_the_manager_built(int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < Cases / 5; i++)
        {
            var condition = RandomGroup(random, depth: 1);
            using var stored = JsonDocument.Parse(RuleJson.Write(condition).ToJsonString());
            using var actions = JsonDocument.Parse("""[{"type":"notify","params":{"audience":"Housekeeping","message":"Check"}}]""");
            var read = RuleReader.Read(_trigger.EventType, stored.RootElement, actions.RootElement);
            Assert.True(read.IsSuccess, read.IsFailure ? string.Join("; ", read.Error.FieldErrors.Select(pair => $"{pair.Key}: {string.Join(",", pair.Value)}")) : null);
            for (var j = 0; j < 10; j++)
            {
                var values = RandomValues(random);
                Assert.Equal(ConditionEvaluator.Evaluate(condition, values), ConditionEvaluator.Evaluate(read.Value.Conditions, values));
            }
        }
    }

    private static ConditionGroup RandomGroup(Random random, int depth)
    {
        var items = new List<Condition>();
        var count = random.Next(0, depth == 1 ? 4 : 3);
        for (var i = 0; i < count; i++)
        {
            items.Add(depth < Limits.MaxGroupDepth && random.Next(4) == 0 ? RandomGroup(random, depth + 1) : RandomComparison(random));
        }

        return new ConditionGroup(random.Next(2) == 0, items);
    }

    private static Comparison RandomComparison(Random random)
    {
        var field = _trigger.Fields[random.Next(_trigger.Fields.Count)];
        var operators = Operators.For(field.Type);
        var op = operators[random.Next(operators.Count)];
        var (min, max) = Operators.Arity(op);
        var count = random.Next(min, Math.Min(max, 3) + 1);
        var operands = Enumerable.Range(0, count).Select(_ => Literal(random, field)).ToList();
        if (op == Operators.Between)
        {
            operands = [.. operands.Cast<decimal>().Order().Cast<object>()];
        }

        return new Comparison(field.Name, op, operands);
    }

    private static (string Field, object Operand) RandomComparable(Random random)
    {
        var field = _trigger.Fields[random.Next(_trigger.Fields.Count)];
        return (field.Name, Literal(random, field));
    }

    private static object Literal(Random random, TriggerField field) => field.Type switch
    {
        FieldType.Number => (decimal)random.Next(0, 6),
        FieldType.Boolean => random.Next(2) == 0,
        FieldType.Enum => field.Values![random.Next(field.Values.Count)],
        _ => "x",
    };

    private static Dictionary<string, object?> RandomValues(Random random) =>
        _trigger.Fields.ToDictionary(field => field.Name, field => random.Next(6) == 0 ? null : Literal(random, field), StringComparer.Ordinal);
}
