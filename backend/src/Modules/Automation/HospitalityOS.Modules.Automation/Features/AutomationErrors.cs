using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Automation.Features;

internal static class AutomationErrors
{
    public static readonly Error RuleNotFound = Error.NotFound("automation.rule_not_found", "The rule was not found.");

    public static readonly Error RuleChanged = Error.Conflict("automation.rule_changed", "The rule was changed by someone else. Reload and try again.");

    public static readonly Error SettingsChanged = Error.Conflict("automation.settings_changed", "The settings were changed by someone else. Reload and try again.");

    public static readonly Error TemplateNotFound = Error.NotFound("automation.template_not_found", "The template was not found.");

    public static readonly Error ExecutionNotFound = Error.NotFound("automation.execution_not_found", "The execution was not found.");

    public static readonly Error NoUser = Error.Unauthorized("automation.no_user", "Sign in to save rules.");

    /// <summary>AU6: the saver must hold every action's permission — per action, so the builder can mark it.</summary>
    public static Error ActionsNotPermitted(IEnumerable<int> indexes) => Error.Validation(
        "automation.action_not_permitted",
        "A rule can only do what you may do yourself.",
        indexes.Select(index => KeyValuePair.Create($"actions[{index}].type", (IEnumerable<string>)["You may not do this yourself."])));

    /// <summary>AU8: the rule's own actions would start it again.</summary>
    public static readonly Error TriggersItself = Error.Validation(
        "automation.rule_triggers_itself",
        "This rule's actions would start the rule again.",
        [KeyValuePair.Create("actions", (IEnumerable<string>)["These actions would start this rule again."])]);

    /// <summary>AU8: the rule and the named enabled rules would start each other.</summary>
    public static Error Cycle(IEnumerable<string> names) => Error.Validation(
        "automation.rule_cycle",
        "This rule and other enabled rules would start each other.",
        [KeyValuePair.Create("rules", names)]);
}
