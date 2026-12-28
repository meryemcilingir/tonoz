using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Automation.Engine;

/// <summary>
/// Runs one engine step in a fresh DI scope — its own unit of work (modules.md §2: each orchestrator call is its own
/// transaction) — with the triggering event's tenant, property and correlation, the event as causation and, for an action,
/// the step's idempotency key and the automation actor (ADR-0035 §5–6).
/// </summary>
internal sealed class ScopeRunner(IServiceScopeFactory scopes, ITenantContext tenant)
{
    public async Task<T> RunAsync<T>(StepContext step, Func<IServiceProvider, Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(work);
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<TenantContext>().Set(tenant.RequireTenantId(), tenant.PropertyId);
        var correlation = services.GetRequiredService<CorrelationContext>();
        correlation.Set(step.CorrelationId);
        correlation.SetCausation(step.CausationId);
        if (step.IdempotencyKey is { } key)
        {
            services.GetRequiredService<IdempotencyKey>().Set(key);
        }

        if (step.ExecutionId is { } execution)
        {
            services.GetRequiredService<AutomationActor>().Set(execution, step.RuleName, step.RuleVersion);
        }

        return await work(services);
    }
}

/// <summary>What a step's scope carries: correlation and causation always; idempotency key and execution for an action.</summary>
internal sealed record StepContext(string CorrelationId, Guid CausationId, string? IdempotencyKey = null, Guid? ExecutionId = null, string? RuleName = null, int? RuleVersion = null);
