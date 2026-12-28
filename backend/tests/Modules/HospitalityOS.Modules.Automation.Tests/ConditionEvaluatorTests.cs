using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>Task 5.1: the evaluator's semantics, operator by operator, and its failure on a value of the wrong type (AU10).</summary>
public sealed class ConditionEvaluatorTests
{
    private static readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal)
    {
        ["category"] = "Towels",
        ["minutesLate"] = 12m,
        ["vip"] = true,
        ["note"] = "Extra pillows please",
        ["missing"] = null,
    };

    [Theory]
    [InlineData("category", "eq", "towels", true)] // strings compare without case
    [InlineData("category", "eq", "Amenities", false)]
    [InlineData("category", "neq", "Amenities", true)]
    [InlineData("note", "contains", "PILLOW", true)]
    [InlineData("note", "contains", "towel", false)]
    public void AU1_string_operators(string field, string op, string value, bool expected) =>
        Assert.Equal(expected, ConditionEvaluator.Evaluate(new Comparison(field, op, [value]), _values));

    [Theory]
    [InlineData("eq", 12, true)]
    [InlineData("neq", 12, false)]
    [InlineData("gt", 11, true)]
    [InlineData("gt", 12, false)]
    [InlineData("gte", 12, true)]
    [InlineData("lt", 13, true)]
    [InlineData("lte", 11, false)]
    public void AU1_number_operators(string op, int value, bool expected) =>
        Assert.Equal(expected, ConditionEvaluator.Evaluate(new Comparison("minutesLate", op, [(decimal)value]), _values));

    [Fact]
    public void AU1_in_between_and_isTrue()
    {
        Assert.True(ConditionEvaluator.Evaluate(new Comparison("category", Operators.In, ["Amenities", "Towels"]), _values));
        Assert.False(ConditionEvaluator.Evaluate(new Comparison("category", Operators.In, ["Amenities"]), _values));
        Assert.True(ConditionEvaluator.Evaluate(new Comparison("minutesLate", Operators.Between, [12m, 30m]), _values));
        Assert.False(ConditionEvaluator.Evaluate(new Comparison("minutesLate", Operators.Between, [13m, 30m]), _values));
        Assert.True(ConditionEvaluator.Evaluate(new Comparison("vip", Operators.IsTrue, []), _values));
        Assert.False(ConditionEvaluator.Evaluate(new Comparison("vip", Operators.Eq, [false]), _values));
    }

    [Fact]
    public void A_missing_value_fails_every_comparison_except_neq()
    {
        foreach (var op in new[] { Operators.Eq, Operators.In, Operators.Gt, Operators.Contains })
        {
            Assert.False(ConditionEvaluator.Evaluate(new Comparison("missing", op, ["x"]), _values));
            Assert.False(ConditionEvaluator.Evaluate(new Comparison("unknown", op, ["x"]), _values));
        }

        Assert.False(ConditionEvaluator.Evaluate(new Comparison("missing", Operators.IsTrue, []), _values));
        Assert.True(ConditionEvaluator.Evaluate(new Comparison("missing", Operators.Neq, ["x"]), _values));
    }

    [Fact]
    public void Groups_all_and_any_and_no_conditions()
    {
        var late = new Comparison("minutesLate", Operators.Gte, [10m]);
        var amenities = new Comparison("category", Operators.Eq, ["Amenities"]);
        Assert.False(ConditionEvaluator.Evaluate(new ConditionGroup(All: true, [late, amenities]), _values));
        Assert.True(ConditionEvaluator.Evaluate(new ConditionGroup(All: false, [late, amenities]), _values));
        Assert.True(ConditionEvaluator.Evaluate(new ConditionGroup(All: true, []), _values));
        Assert.False(ConditionEvaluator.Evaluate(new ConditionGroup(All: false, []), _values));
        Assert.True(ConditionEvaluator.Evaluate(null, _values));
        Assert.True(ConditionEvaluator.Evaluate(new ConditionGroup(All: true, [new ConditionGroup(All: false, [amenities, late])]), _values));
    }

    [Fact]
    public void AU10_a_value_of_the_wrong_type_throws_a_condition_evaluation_error_instead_of_guessing()
    {
        // A stored rule compares a number field with a text (the catalog changed): the engine records ConditionFailed.
        Assert.Throws<ConditionEvaluationException>(() => ConditionEvaluator.Evaluate(new Comparison("minutesLate", Operators.Gt, ["ten"]), _values));
        Assert.Throws<ConditionEvaluationException>(() => ConditionEvaluator.Evaluate(new Comparison("category", Operators.Eq, [3m]), _values));
        Assert.Throws<ConditionEvaluationException>(() => ConditionEvaluator.Evaluate(new Comparison("category", Operators.IsTrue, []), _values));
        Assert.Throws<ConditionEvaluationException>(() => ConditionEvaluator.Evaluate(new Comparison("category", "matches", ["T.*"]), _values));
    }
}
