using System.Globalization;

namespace HospitalityOS.Modules.Automation.Dsl;

/// <summary>The type of a trigger field (automation-engine.md §2): it decides the operators and the literal values a condition may use.</summary>
internal enum FieldType
{
    String,
    Number,
    Boolean,
    Enum,
}

/// <summary>The comparison operators of the DSL (AU1): a fixed list, no expressions.</summary>
internal static class Operators
{
    public const string Eq = "eq";
    public const string Neq = "neq";
    public const string In = "in";
    public const string Gt = "gt";
    public const string Gte = "gte";
    public const string Lt = "lt";
    public const string Lte = "lte";
    public const string Between = "between";
    public const string Contains = "contains";
    public const string IsTrue = "isTrue";

    /// <summary>The operators the builder offers, and the validator accepts, for a field of <paramref name="type"/>.</summary>
    public static IReadOnlyList<string> For(FieldType type) => type switch
    {
        FieldType.Number => [Eq, Neq, In, Gt, Gte, Lt, Lte, Between],
        FieldType.String => [Eq, Neq, In, Contains],
        FieldType.Enum => [Eq, Neq, In],
        FieldType.Boolean => [IsTrue, Eq],
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>How many literal values the operator takes: <c>(min, max)</c>.</summary>
    public static (int Min, int Max) Arity(string op) => op switch
    {
        IsTrue => (0, 0),
        Between => (2, 2),
        In => (1, Limits.MaxInValues),
        _ => (1, 1),
    };
}

/// <summary>Size limits of a rule (ADR-0035 §2).</summary>
internal static class Limits
{
    public const int MaxGroupDepth = 2;
    public const int MaxComparisons = 10;
    public const int MaxInValues = 20;
    public const int MaxStringLength = 100;
    public const int MaxActions = 5;
    public const int MaxNameLength = 120;
}

/// <summary>A node of a rule's conditions: a group or a comparison.</summary>
internal abstract record Condition;

/// <summary><c>all</c> (every item holds) or <c>any</c> (at least one holds). An empty <c>all</c> holds, an empty <c>any</c> does not.</summary>
internal sealed record ConditionGroup(bool All, IReadOnlyList<Condition> Items) : Condition;

/// <summary>
/// One comparison of a field with literal values, already typed by the validator: <see cref="string"/> for strings and
/// enums, <see cref="decimal"/> for numbers, <see cref="bool"/> for booleans.
/// </summary>
internal sealed record Comparison(string Field, string Operator, IReadOnlyList<object> Operands) : Condition;

/// <summary>A stored condition no longer fits the values it is evaluated with (a field changed type): AU10, never retried.</summary>
internal sealed class ConditionEvaluationException(string message) : Exception(message);

/// <summary>
/// The pure evaluator (task 5.1): a function of the conditions and the field values only — no clock, no I/O, no state.
/// A missing value (<see langword="null"/>) makes every comparison false except <c>neq</c>.
/// </summary>
internal static class ConditionEvaluator
{
    /// <summary>True when <paramref name="condition"/> holds for <paramref name="values"/>; a rule without conditions always holds.</summary>
    public static bool Evaluate(Condition? condition, IReadOnlyDictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return condition switch
        {
            null => true,
            ConditionGroup { All: true } group => group.Items.All(item => Evaluate(item, values)),
            ConditionGroup group => group.Items.Any(item => Evaluate(item, values)),
            Comparison comparison => Compare(comparison, values.TryGetValue(comparison.Field, out var value) ? value : null),
            _ => throw new ConditionEvaluationException($"Unknown condition node {condition.GetType().Name}."),
        };
    }

    internal static bool Compare(Comparison comparison, object? actual)
    {
        if (actual is null)
        {
            return comparison.Operator == Operators.Neq;
        }

        var operands = comparison.Operands;
        return comparison.Operator switch
        {
            Operators.Eq => AreEqual(actual, Single(comparison)),
            Operators.Neq => !AreEqual(actual, Single(comparison)),
            Operators.In => operands.Any(operand => AreEqual(actual, operand)),
            Operators.Gt => Number(actual) > Number(Single(comparison)),
            Operators.Gte => Number(actual) >= Number(Single(comparison)),
            Operators.Lt => Number(actual) < Number(Single(comparison)),
            Operators.Lte => Number(actual) <= Number(Single(comparison)),
            Operators.Between => operands.Count == 2 && Number(actual) >= Number(operands[0]) && Number(actual) <= Number(operands[1]),
            Operators.Contains => Text(actual).Contains(Text(Single(comparison)), StringComparison.OrdinalIgnoreCase),
            Operators.IsTrue => actual is bool flag ? flag : throw Mismatch(comparison.Field, actual),
            _ => throw new ConditionEvaluationException($"Unknown operator '{comparison.Operator}'."),
        };
    }

    private static object Single(Comparison comparison) =>
        comparison.Operands.Count == 1 ? comparison.Operands[0] : throw new ConditionEvaluationException($"'{comparison.Operator}' on '{comparison.Field}' needs one value.");

    private static bool AreEqual(object actual, object operand) => (actual, operand) switch
    {
        (string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase),
        (decimal left, decimal right) => left == right,
        (bool left, bool right) => left == right,
        _ => throw Mismatch(operand.ToString() ?? string.Empty, actual),
    };

    private static decimal Number(object value) => value as decimal? ?? throw Mismatch(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, value);

    private static string Text(object value) => value as string ?? throw Mismatch(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, value);

    private static ConditionEvaluationException Mismatch(string what, object actual) =>
        new($"A value of type {actual.GetType().Name} cannot be compared with '{what}'.");
}

/// <summary>
/// Three-valued reading of conditions for the static loop check (AU8): given the fields an action is known to set on the
/// event it causes (e.g. a cleaning task of type <c>TouchUp</c>), can the conditions still hold? Unknown fields may hold
/// anything, so the answer is "no" only when the known values rule the conditions out.
/// </summary>
internal static class ConditionAnalysis
{
    public static bool CanMatch(Condition? condition, IReadOnlyDictionary<string, object> known)
    {
        ArgumentNullException.ThrowIfNull(known);
        return Possible(condition, known) != false;
    }

    /// <returns><see langword="true"/> holds for sure, <see langword="false"/> cannot hold, <see langword="null"/> unknown.</returns>
    private static bool? Possible(Condition? condition, IReadOnlyDictionary<string, object> known)
    {
        switch (condition)
        {
            case null:
                return true;
            case Comparison comparison when known.TryGetValue(comparison.Field, out var value):
                try
                {
                    return ConditionEvaluator.Compare(comparison, value);
                }
                catch (ConditionEvaluationException)
                {
                    return null;
                }

            case Comparison:
                return null;
            case ConditionGroup group:
                var results = group.Items.Select(item => Possible(item, known)).ToList();
                if (group.All)
                {
                    return results.Contains(false) ? false : results.All(result => result == true) ? true : null;
                }

                return results.Contains(true) ? true : results.All(result => result == false) ? false : null;
            default:
                return null;
        }
    }
}
