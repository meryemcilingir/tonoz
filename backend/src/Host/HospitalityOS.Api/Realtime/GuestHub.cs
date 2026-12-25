using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.SignalR;

namespace HospitalityOS.Api.Realtime;

/// <summary>
/// The guest app's realtime channel (<c>/hubs/guest</c>, task 3.3): server → client only. A connection joins exactly one
/// group, its own stay's, taken from the validated guest JWT (rule T3: never from client input). The endpoint policy has
/// already checked that the guest access token is active and the stay in house (G1); a token revoked later (check-out)
/// keeps a connection that only receives hints — every reload goes through the API, which then answers 401.
/// </summary>
internal sealed partial class GuestHub(TenantContext tenantContext, ScopePrincipal scopePrincipal, ICurrentGuest guest, ILogger<GuestHub> logger) : Hub
{
    /// <summary>The client method every message is sent to (same envelope as the staff hub).</summary>
    public const string MessageMethod = "message";

    public override async Task OnConnectedAsync()
    {
        var principal = Context.User ?? throw new HubException("Unauthenticated.");
        scopePrincipal.Set(principal);
        if (TenantClaims.TryResolve(principal, out var tenantId, out var propertyId) != TenantClaimsOutcome.Resolved
            || propertyId is not { } property
            || guest.StayId is not { } stayId)
        {
            LogRefused(logger);
            Context.Abort();
            return;
        }

        tenantContext.Set(tenantId, property);
        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Stay(tenantId, property, stayId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Guest realtime connection refused: no tenant, property or stay in the token")]
    private static partial void LogRefused(ILogger logger);
}
