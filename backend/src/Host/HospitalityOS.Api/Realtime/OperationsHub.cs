using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.SignalR;

namespace HospitalityOS.Api.Realtime;

/// <summary>
/// The staff realtime channel (<c>/hubs/ops</c>, realtime.md §2): server → client only, so it has no client-callable
/// methods. On connect, groups are derived from the access token's claims and the caller's resolved permissions —
/// never from client input (rule T3). Membership is re-evaluated on every (re)connect.
/// </summary>
internal sealed partial class OperationsHub(
    TenantContext tenantContext,
    ScopePrincipal scopePrincipal,
    ICurrentUser currentUser,
    IPermissionResolver permissions,
    ILogger<OperationsHub> logger)
    : Hub
{
    public const string Route = "/hubs/ops";

    /// <summary>The client method every message is sent to.</summary>
    public const string MessageMethod = "message";

    public override async Task OnConnectedAsync()
    {
        // A hub invocation runs in its own scope: restore user and tenant from the connection's validated token.
        var principal = Context.User ?? throw new HubException("Unauthenticated.");
        scopePrincipal.Set(principal);
        if (TenantClaims.TryResolve(principal, out var tenantId, out var propertyId) != TenantClaimsOutcome.Resolved
            || propertyId is not { } property
            || currentUser.UserId is not { } userId)
        {
            LogRefused(logger, "no tenant, property or user in the token");
            Context.Abort();
            return;
        }

        tenantContext.Set(tenantId, property);
        var granted = await permissions.GetPermissionsAsync(Context.ConnectionAborted);
        if (granted.Count == 0)
        {
            // No active membership, or the property is not an active property of the tenant.
            LogRefused(logger, "no permission in the active property");
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.User(tenantId, property, userId), Context.ConnectionAborted);
        if (granted.Contains(Permissions.Timeline.View))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Property(tenantId, property), Context.ConnectionAborted);
        }

        if (granted.Contains(Permissions.Housekeeping.BoardView))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Board(tenantId, property), Context.ConnectionAborted);
        }

        if (granted.Contains(Permissions.Housekeeping.TasksExecute) || granted.Contains(Permissions.Housekeeping.TasksAssign))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Department(tenantId, property, Department.Housekeeping), Context.ConnectionAborted);
        }

        if (granted.Contains(Permissions.WorkOrders.Execute) || granted.Contains(Permissions.WorkOrders.Assign))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Department(tenantId, property, Department.Maintenance), Context.ConnectionAborted);
        }

        if (granted.Contains(Permissions.Requests.Manage))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Department(tenantId, property, Department.GuestServices), Context.ConnectionAborted);
        }

        if (granted.Contains(Permissions.Orders.View))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Department(tenantId, property, Department.Dining), Context.ConnectionAborted);
        }

        await base.OnConnectedAsync();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Realtime connection refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, string reason);
}
