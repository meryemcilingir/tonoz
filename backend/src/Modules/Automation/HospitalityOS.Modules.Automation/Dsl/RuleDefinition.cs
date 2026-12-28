using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.Automation.Catalog;

namespace HospitalityOS.Modules.Automation.Dsl;

/// <summary>One action of a rule with its validated parameters. <paramref name="StopOnFailure"/>: a failure skips the actions after it.</summary>
internal sealed record ActionSpec(string Type, IReadOnlyDictionary<string, string> Parameters, bool StopOnFailure);

/// <summary>A rule's validated definition: "when <see cref="Trigger"/> and <see cref="Conditions"/> then <see cref="Actions"/>".</summary>
internal sealed record RuleDefinition(TriggerDefinition Trigger, Condition? Conditions, IReadOnlyList<ActionSpec> Actions)
{
    /// <summary>The conditions in their stored form (normalised: typed values, no unknown properties); <see langword="null"/> without conditions.</summary>
    public JsonNode? ConditionsJson() => Conditions is null ? null : RuleJson.Write(Conditions);

    public JsonArray ActionsJson() => RuleJson.Write(Actions);

    /// <summary>The events this rule's actions can cause (AU8).</summary>
    public IEnumerable<CausedEvent> Causes() =>
        Actions.SelectMany(action => ActionCatalog.Find(action.Type) is { } definition ? definition.Causes(action.Parameters) : []);
}

/// <summary>
/// Reads and validates a rule against the catalogs (AU1): known trigger, fields, operators and value types, at most two
/// levels of groups, at most <see cref="Limits.MaxComparisons"/> comparisons, 1–<see cref="Limits.MaxActions"/> known
/// actions whose parameters are valid and whose subject the trigger provides. Every problem is reported with its path.
/// </summary>
internal static class RuleReader
{
    public const string InvalidRuleCode = "automation.invalid_rule";

    public static Result<RuleDefinition> Read(string? trigger, JsonElement? conditions, JsonElement? actions)
    {
        var errors = new Errors();
        var definition = trigger is null ? null : TriggerCatalog.Find(trigger);
        if (definition is null)
        {
            errors.Add("trigger", "Unknown trigger.");
            return errors.ToError();
        }

        Condition? condition = null;
        if (conditions is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } root)
        {
            var count = 0;
            condition = ReadGroup(root, "conditions", depth: 1, definition, errors, ref count);
            if (count > Limits.MaxComparisons)
            {
                errors.Add("conditions", $"At most {Limits.MaxComparisons} comparisons.");
            }
        }

        var specs = ReadActions(actions, definition, errors);
        return errors.Any ? errors.ToError() : new RuleDefinition(definition, condition, specs);
    }

    private static ConditionGroup? ReadGroup(JsonElement element, string path, int depth, TriggerDefinition trigger, Errors errors, ref int count)
    {
        if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Count() != 1
            || !(element.TryGetProperty("all", out var items) || element.TryGetProperty("any", out items)) || items.ValueKind != JsonValueKind.Array)
        {
            errors.Add(path, "A group is {\"all\": [...]} or {\"any\": [...]}.");
            return null;
        }

        if (depth > Limits.MaxGroupDepth)
        {
            errors.Add(path, $"Groups can be nested at most {Limits.MaxGroupDepth} levels deep.");
            return null;
        }

        var all = element.TryGetProperty("all", out _);
        var key = all ? "all" : "any";
        var children = new List<Condition>();
        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var itemPath = $"{path}.{key}[{index++}]";
            Condition? child = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("field", out _)
                ? ReadComparison(item, itemPath, trigger, errors, ref count)
                : ReadGroup(item, itemPath, depth + 1, trigger, errors, ref count);
            if (child is not null)
            {
                children.Add(child);
            }
        }

        return new ConditionGroup(all, children);
    }

    private static Comparison? ReadComparison(JsonElement element, string path, TriggerDefinition trigger, Errors errors, ref int count)
    {
        count++;
        var name = Text(element, "field");
        var op = Text(element, "op");
        if (element.EnumerateObject().Any(property => property.Name is not ("field" or "op" or "value")))
        {
            errors.Add(path, "A comparison has only field, op and value.");
        }

        if (name is null || trigger.Field(name) is not { } field)
        {
            errors.Add($"{path}.field", "Unknown field for this trigger.");
            return null;
        }

        if (op is null || !Operators.For(field.Type).Contains(op))
        {
            errors.Add($"{path}.op", $"Operator not allowed for a {field.Type.ToString().ToLowerInvariant()} field.");
            return null;
        }

        var operands = new List<object>();
        var hasValue = element.TryGetProperty("value", out var value) && value.ValueKind != JsonValueKind.Null;
        var (min, max) = Operators.Arity(op);
        if (max == 0)
        {
            if (hasValue)
            {
                errors.Add($"{path}.value", "This operator takes no value.");
            }

            return new Comparison(name, op, operands);
        }

        IEnumerable<JsonElement> literals = !hasValue ? [] : max > 1 ? (value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : []) : [value];
        var literalPath = $"{path}.value";
        foreach (var literal in literals)
        {
            if (Literal(literal, field) is { } typed)
            {
                operands.Add(typed);
            }
            else
            {
                errors.Add(literalPath, LiteralMessage(field));
                return null;
            }
        }

        if (operands.Count < min || operands.Count > max)
        {
            errors.Add(literalPath, max == 1 ? "One value is required." : min == max ? $"Exactly {min} values are required." : $"Between {min} and {max} values are required.");
            return null;
        }

        if (op == Operators.Between && (decimal)operands[0] > (decimal)operands[1])
        {
            errors.Add(literalPath, "The first value must not be greater than the second.");
            return null;
        }

        return new Comparison(name, op, operands);
    }

    private static object? Literal(JsonElement literal, TriggerField field) => field.Type switch
    {
        FieldType.Number when literal.ValueKind == JsonValueKind.Number && literal.TryGetDecimal(out var number) => number,
        FieldType.Boolean when literal.ValueKind is JsonValueKind.True or JsonValueKind.False => literal.GetBoolean(),
        FieldType.String when literal.ValueKind == JsonValueKind.String && literal.GetString() is { Length: > 0 and <= Limits.MaxStringLength } text => text,
        FieldType.Enum when literal.ValueKind == JsonValueKind.String && field.Values!.FirstOrDefault(candidate => candidate == literal.GetString()) is { } known => known,
        _ => null,
    };

    private static string LiteralMessage(TriggerField field) => field.Type switch
    {
        FieldType.Number => "A number is required.",
        FieldType.Boolean => "true or false is required.",
        FieldType.Enum => $"One of: {string.Join(", ", field.Values!)}.",
        _ => $"A text of 1–{Limits.MaxStringLength} characters is required.",
    };

    private static List<ActionSpec> ReadActions(JsonElement? actions, TriggerDefinition trigger, Errors errors)
    {
        var specs = new List<ActionSpec>();
        if (actions is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() is 0 or > Limits.MaxActions)
        {
            errors.Add("actions", $"Between 1 and {Limits.MaxActions} actions are required.");
            return specs;
        }

        var index = 0;
        foreach (var item in list.EnumerateArray())
        {
            var path = $"actions[{index++}]";
            if (ReadAction(item, path, trigger, errors) is { } spec)
            {
                specs.Add(spec);
            }
        }

        return specs;
    }

    private static ActionSpec? ReadAction(JsonElement item, string path, TriggerDefinition trigger, Errors errors)
    {
        if (item.ValueKind != JsonValueKind.Object || Text(item, "type") is not { } type || ActionCatalog.Find(type) is not { } action)
        {
            errors.Add($"{path}.type", "Unknown action.");
            return null;
        }

        if ((action.Needs & trigger.Provides) != action.Needs)
        {
            errors.Add($"{path}.type", $"This trigger has no {action.Needs.ToString().ToLowerInvariant()} for this action.");
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        var given = item.TryGetProperty("params", out var raw) && raw.ValueKind == JsonValueKind.Object ? raw : default;
        if (given.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in given.EnumerateObject().Where(property => action.Parameter(property.Name) is null))
            {
                errors.Add($"{path}.params.{property.Name}", "Unknown parameter.");
            }
        }

        var valid = true;
        foreach (var parameter in action.Parameters)
        {
            var value = given.ValueKind == JsonValueKind.Object && given.TryGetProperty(parameter.Name, out var element) && element.ValueKind == JsonValueKind.String
                ? element.GetString()!.Trim()
                : null;
            var parameterPath = $"{path}.params.{parameter.Name}";
            if (string.IsNullOrEmpty(value))
            {
                if (parameter.Required)
                {
                    errors.Add(parameterPath, "Required.");
                    valid = false;
                }

                continue;
            }

            if (parameter.Type == FieldType.Enum ? !parameter.Values!.Contains(value, StringComparer.Ordinal) : value.Length > parameter.MaxLength)
            {
                errors.Add(parameterPath, parameter.Type == FieldType.Enum ? $"One of: {string.Join(", ", parameter.Values!)}." : $"At most {parameter.MaxLength} characters.");
                valid = false;
                continue;
            }

            parameters[parameter.Name] = value;
        }

        var stop = item.TryGetProperty("stopOnFailure", out var flag) && flag.ValueKind == JsonValueKind.True;
        return valid ? new ActionSpec(type, parameters, stop) : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed class Errors
    {
        private readonly Dictionary<string, List<string>> _byPath = new(StringComparer.Ordinal);

        public bool Any => _byPath.Count > 0;

        public void Add(string path, string message)
        {
            if (!_byPath.TryGetValue(path, out var messages))
            {
                _byPath[path] = messages = [];
            }

            messages.Add(message);
        }

        public Error ToError() =>
            Error.Validation(InvalidRuleCode, "The rule is not valid.", _byPath.Select(pair => KeyValuePair.Create(pair.Key, (IEnumerable<string>)pair.Value)));
    }
}

/// <summary>The stored (normalised) JSON form of conditions and actions — what <see cref="RuleReader"/> reads back.</summary>
internal static class RuleJson
{
    public static JsonNode Write(Condition condition) => condition switch
    {
        ConditionGroup group => new JsonObject { [group.All ? "all" : "any"] = new JsonArray([.. group.Items.Select(Write)]) },
        Comparison comparison => WriteComparison(comparison),
        _ => throw new ArgumentOutOfRangeException(nameof(condition)),
    };

    public static JsonArray Write(IEnumerable<ActionSpec> actions) =>
        new([.. actions.Select(action =>
        {
            var node = new JsonObject
            {
                ["type"] = action.Type,
                ["params"] = new JsonObject([.. action.Parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value))]),
            };
            if (action.StopOnFailure)
            {
                node["stopOnFailure"] = true;
            }

            return (JsonNode)node;
        })]);

    private static JsonObject WriteComparison(Comparison comparison)
    {
        var node = new JsonObject { ["field"] = comparison.Field, ["op"] = comparison.Operator };
        var (_, max) = Operators.Arity(comparison.Operator);
        if (max == 1)
        {
            node["value"] = Literal(comparison.Operands[0]);
        }
        else if (max > 1)
        {
            node["value"] = new JsonArray([.. comparison.Operands.Select(Literal)]);
        }

        return node;
    }

    private static JsonNode? Literal(object operand) => operand switch
    {
        decimal number => JsonValue.Create(number),
        bool flag => JsonValue.Create(flag),
        string text => JsonValue.Create(text),
        _ => throw new ArgumentOutOfRangeException(nameof(operand), Convert.ToString(operand, CultureInfo.InvariantCulture)),
    };
}
