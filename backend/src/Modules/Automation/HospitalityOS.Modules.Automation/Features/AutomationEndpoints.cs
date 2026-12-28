using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Modules.Automation.Features;

/// <summary>
/// <c>/api/automations</c>: catalog, rules, templates, executions and limits — <c>automations.manage</c> (OW, GM); the dry-run
/// — <c>automations.dry-run</c>.
/// </summary>
internal static class AutomationEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/automations").WithTags("Automations");

        group.MapGet(
                "/catalog",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetCatalog(), cancellationToken)).ToHttpResult())
            .WithName("GetAutomationCatalog")
            .RequirePermission(Permissions.Automations.Manage);

        var rules = group.MapGroup("/rules");
        rules.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListRules(), cancellationToken)).ToHttpResult())
            .WithName("ListAutomationRules")
            .RequirePermission(Permissions.Automations.Manage);

        rules.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetRule(id), cancellationToken)).ToHttpResult())
            .WithName("GetAutomationRule")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Automations.Manage);

        rules.MapPost(
                string.Empty,
                async (RuleBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SaveRule(null, body.Name, body.Trigger, body.Conditions, body.Actions, body.IsEnabled, null), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/automations/rules/{created.Id}", created)))
            .WithName("CreateAutomationRule")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Automations.Manage);

        rules.MapPut(
                "/{id:guid}",
                async (Guid id, RuleBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SaveRule(id, body.Name, body.Trigger, body.Conditions, body.Actions, body.IsEnabled, body.RowVersion), cancellationToken)).ToHttpResult())
            .WithName("UpdateAutomationRule")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Automations.Manage);

        rules.MapPut(
                "/{id:guid}/enabled",
                async (Guid id, RuleEnabledBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetRuleEnabled(id, body.IsEnabled, body.RowVersion), cancellationToken)).ToHttpResult())
            .WithName("SetAutomationRuleEnabled")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Automations.Manage);

        rules.MapDelete(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new DeleteRule(id), cancellationToken)).ToHttpResult())
            .WithName("DeleteAutomationRule")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Automations.Manage);

        group.MapPost(
                "/templates/{key}/rules",
                async (string key, TemplateRuleBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    TemplateRules.ToSave(key, body.Name, body.IsEnabled) is { } save
                        ? (await dispatcher.SendAsync(save, cancellationToken)).ToHttpResult(created => TypedResults.Created($"/api/automations/rules/{created.Id}", created))
                        : AutomationErrors.TemplateNotFound.ToProblem())
            .WithName("CreateAutomationRuleFromTemplate")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Automations.Manage);

        // AU5 (task 5.4): what a rule — saved or not — would have done on the last 30 days of the Ops Timeline; never acts.
        group.MapPost(
                "/dry-run",
                async (DryRunBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new DryRun(body.Trigger, body.Conditions, body.Actions), cancellationToken)).ToHttpResult())
            .WithName("DryRunAutomationRule")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Automations.DryRun);

        var executions = group.MapGroup("/executions");
        executions.MapGet(
                string.Empty,
                async (Guid? ruleId, int? page, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListExecutions(ruleId, page ?? 0), cancellationToken)).ToHttpResult())
            .WithName("ListAutomationExecutions")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Automations.Manage);

        executions.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetExecution(id), cancellationToken)).ToHttpResult())
            .WithName("GetAutomationExecution")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Automations.Manage);

        group.MapGet(
                "/settings",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetAutomationSettings(), cancellationToken)).ToHttpResult())
            .WithName("GetAutomationSettings")
            .RequirePermission(Permissions.Automations.Manage);

        group.MapPut(
                "/settings",
                async (AutomationSettingsBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetAutomationSettings(body.RuleHourlyLimit, body.PropertyHourlyLimit, body.RowVersion), cancellationToken)).ToHttpResult())
            .WithName("SetAutomationSettings")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Automations.Manage);
    }
}
