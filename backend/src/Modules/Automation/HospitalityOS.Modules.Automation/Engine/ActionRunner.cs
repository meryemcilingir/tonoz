using System.Security.Cryptography;
using System.Text;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Dsl;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Maintenance.Contracts;
using HospitalityOS.Modules.Notifications.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HospitalityOS.Modules.Automation.Engine;

/// <summary>The subjects an action can act on, taken from the triggering event.</summary>
internal sealed record ActionSubjects(Guid? RoomId, Guid? StayId, Guid? RequestId);

/// <summary>
/// Step 2 (ADR-0035 §4, §6): one action. AU9 first — does the rule's owner still hold the permission a person needs for it
/// in this property? — then the module's own command in a fresh scope under <c>automation:{executionId}:{index}</c>, so a
/// retry replays the module's stored result instead of acting twice.
/// </summary>
internal sealed partial class ActionRunner(IIdentityApi identity, ScopeRunner scopes, ILogger<ActionRunner> logger)
{
    public const string OwnerLacksPermissionCode = "automation.owner_lacks_permission";
    public const string SubjectMissingCode = "automation.subject_missing";
    public const string ActionErrorCode = "automation.action_error";

    public async Task<ActionResult> RunAsync(ActionContext context, ActionSpec action, int index, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(action);
        if (ActionCatalog.Find(action.Type) is not { } definition)
        {
            return new ActionResult(index, action.Type, ActionOutcome.Failed, ActionErrorCode, null);
        }

        if (!await identity.HasPermissionAsync(context.OwnerId, definition.Permission, cancellationToken))
        {
            return new ActionResult(index, action.Type, ActionOutcome.Denied, OwnerLacksPermissionCode, null);
        }

        var subjects = context.Subjects;
        if ((definition.Needs.HasFlag(Subjects.Room) && subjects.RoomId is null) || (definition.Needs.HasFlag(Subjects.Request) && subjects.RequestId is null))
        {
            return new ActionResult(index, action.Type, ActionOutcome.Failed, SubjectMissingCode, null);
        }

        var step = new StepContext(context.CorrelationId, context.TriggerEventId, $"automation:{context.ExecutionId:N}:{index}", context.ExecutionId, context.RuleName, context.RuleVersion);
        try
        {
            var outcome = await scopes.RunAsync(step, services => ExecuteAsync(services, context, action, index, cancellationToken));
            return outcome.IsSuccess
                ? new ActionResult(index, action.Type, ActionOutcome.Succeeded, null, outcome.Value.Id)
                : new ActionResult(index, action.Type, ActionOutcome.Failed, outcome.Error.Code, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogActionFailed(logger, exception, action.Type, context.ExecutionId);
            return new ActionResult(index, action.Type, ActionOutcome.Failed, ActionErrorCode, null);
        }
    }

    /// <summary>A stable id for one action of one execution: the notification's source (one notification per recipient, however often it runs).</summary>
    public static Guid ActionId(Guid executionId, int index)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{executionId:N}:{index}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static async Task<Result<Created>> ExecuteAsync(IServiceProvider services, ActionContext context, ActionSpec action, int index, CancellationToken cancellationToken)
    {
        var parameters = action.Parameters;
        string? Parameter(string name) => parameters.GetValueOrDefault(name);
        switch (action.Type)
        {
            case ActionCatalog.Notify:
                var notified = await services.GetRequiredService<INotificationsAutomation>().NotifyAsync(
                    ActionId(context.ExecutionId, index), ActionCatalog.Audiences[Parameter("audience")!], context.RuleName, Parameter("message")!, context.Subjects.RoomId,
                    $"/automations/executions/{context.ExecutionId}", cancellationToken);
                return notified.IsSuccess ? new Created(null) : notified.Error;
            case ActionCatalog.CreateServiceRequest:
                var request = await services.GetRequiredService<IGuestServicesAutomation>().CreateRequestAsync(
                    context.Subjects.RoomId!.Value, Parameter("category")!, Parameter("note"), cancellationToken);
                return request.IsSuccess ? new Created(request.Value) : request.Error;
            case ActionCatalog.CreateHousekeepingTask:
                var task = await services.GetRequiredService<IHousekeepingAutomation>().CreateTaskAsync(context.Subjects.RoomId!.Value, Parameter("note")!, cancellationToken);
                return task.IsSuccess ? new Created(task.Value) : task.Error;
            case ActionCatalog.CreateWorkOrder:
                var order = await services.GetRequiredService<IMaintenanceAutomation>().CreateWorkOrderAsync(
                    context.Subjects.RoomId!.Value, Parameter("category")!, Parameter("priority")!, Parameter("note")!, cancellationToken);
                return order.IsSuccess ? new Created(order.Value) : order.Error;
            case ActionCatalog.SetRequestPriority:
                var priority = await services.GetRequiredService<IGuestServicesAutomation>().SetPriorityAsync(context.Subjects.RequestId!.Value, Parameter("priority")!, cancellationToken);
                return priority.IsSuccess ? new Created(context.Subjects.RequestId) : priority.Error;
            default:
                return Error.Validation(ActionErrorCode, "Unknown action.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Automation action {Action} of execution {ExecutionId} failed")]
    private static partial void LogActionFailed(ILogger logger, Exception exception, string action, Guid executionId);
}

/// <summary>What an action created (a request, a task, a work order) or changed (a request); none for a notification.</summary>
internal sealed record Created(Guid? Id);

/// <summary>What every action of one execution shares.</summary>
internal sealed record ActionContext(Guid ExecutionId, string RuleName, UserId OwnerId, Guid TriggerEventId, string CorrelationId, ActionSubjects Subjects, int RuleVersion = 0);
