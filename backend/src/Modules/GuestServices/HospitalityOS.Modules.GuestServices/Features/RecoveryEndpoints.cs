using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Modules.GuestServices.Features;

internal sealed record RecoveryActionBody(string Kind, string Text);

internal sealed record RecoveryCreditBody(decimal Amount, string Text);

internal sealed record RecoveryResolutionBody(string Resolution, uint? Version);

internal sealed record RecoverySettingsBody(int UnresolvedHours, int Threshold, decimal? OwnerAlertAmount, IReadOnlyDictionary<string, int>? Weights, uint? Version);

/// <summary>The Guest Recovery Engine for managers (task 4.7): <c>/api/recovery</c>.</summary>
internal static class RecoveryEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var recovery = endpoints.MapGroup("/api/recovery").WithTags("Guest recovery");
        var cases = recovery.MapGroup("/cases");

        cases.MapGet(
                string.Empty,
                async (string? status, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListRecoveryCases(status), cancellationToken)).ToHttpResult())
            .WithName("ListRecoveryCases")
            .RequirePermission(Permissions.Recovery.CasesManage);

        cases.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetRecoveryCase(id), cancellationToken)).ToHttpResult())
            .WithName("GetRecoveryCase")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Recovery.CasesManage);

        cases.MapPost(
                "/{id:guid}/actions",
                async (Guid id, RecoveryActionBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new RecordRecoveryAction(id, body.Kind, body.Text), cancellationToken)).ToHttpResult())
            .WithName("RecordRecoveryAction")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Recovery.CasesManage);

        // A money operation (owner, 2026-12-27): its own sensitive permission; above the B6 limit the GM approves.
        cases.MapPost(
                "/{id:guid}/credits",
                async (Guid id, RecoveryCreditBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new GrantRecoveryCredit(id, body.Amount, body.Text), cancellationToken)).ToHttpResult())
            .WithName("GrantRecoveryCredit")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Recovery.Compensate);

        cases.MapPost(
                "/{id:guid}/resolution",
                async (Guid id, RecoveryResolutionBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ResolveRecoveryCase(id, body.Resolution, body.Version), cancellationToken)).ToHttpResult())
            .WithName("ResolveRecoveryCase")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Recovery.CasesManage);

        var credits = recovery.MapGroup("/credits");
        credits.MapPost(
                "/{id:guid}/approval",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new DecideRecoveryCredit(id, true), cancellationToken)).ToHttpResult())
            .WithName("ApproveRecoveryCredit")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Recovery.ApproveCompensation);

        credits.MapPost(
                "/{id:guid}/rejection",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new DecideRecoveryCredit(id, false), cancellationToken)).ToHttpResult())
            .WithName("RejectRecoveryCredit")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Recovery.ApproveCompensation);

        recovery.MapGet(
                "/settings",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetRecoverySettings(), cancellationToken)).ToHttpResult())
            .WithName("GetRecoverySettings")
            .RequirePermission(Permissions.Recovery.CasesManage);

        recovery.MapPut(
                "/settings",
                async (RecoverySettingsBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetRecoverySettings(
                        body.UnresolvedHours, body.Threshold, body.OwnerAlertAmount ?? Domain.RecoverySettings.DefaultOwnerAlertAmount, body.Weights ?? new Dictionary<string, int>(), body.Version), cancellationToken)).ToHttpResult())
            .WithName("SetRecoverySettings")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Sla.PoliciesManage);
    }
}
