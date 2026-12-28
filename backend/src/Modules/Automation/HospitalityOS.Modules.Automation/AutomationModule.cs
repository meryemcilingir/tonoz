using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Automation;

/// <summary>
/// Composition entry point of the Automation module (schema <c>automation</c>, docs/03-modules/automation.md, ADR-0035).
/// Task 5.1: the rule DSL — trigger and action catalogs, the pure evaluator, the validator, the static loop check and the
/// templates. The engine, the rules API and the dry-run follow in 5.2–5.4. The only public type of the module project.
/// </summary>
public static class AutomationModule
{
    public static IServiceCollection AddAutomationModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
