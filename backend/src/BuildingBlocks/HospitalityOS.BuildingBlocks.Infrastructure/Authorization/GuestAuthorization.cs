using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Authorization;

/// <summary>The one guest capability a guest endpoint declares (security-and-authorization.md §5, ADR-0022).</summary>
public sealed record GuestCapabilityMetadata(string Capability);

/// <summary>
/// The caller is a guest (<c>typ=guest</c>) whose guest access token is still active — not revoked, not expired, the stay
/// in house (<see cref="IGuestAccessValidator"/>) — and the endpoint's capability is one of the fixed guest capabilities.
/// </summary>
public sealed class GuestAccessRequirement : IAuthorizationRequirement
{
    public GuestAccessRequirement(string capability)
    {
        if (!GuestCapabilities.All.Contains(capability ?? string.Empty))
        {
            throw new ArgumentException($"'{capability}' is not a guest capability (BuildingBlocks.Authorization.GuestCapabilities).", nameof(capability));
        }

        Capability = capability!;
    }

    public string Capability { get; }

    public override string ToString() => $"Guest capability {Capability}";
}

/// <summary>Errors of the guest access check.</summary>
public static class GuestAuthorizationErrors
{
    /// <summary>The guest token behind the JWT was revoked or expired, or the stay has ended (G1). Answered as 401.</summary>
    public static readonly Error AccessEnded = Error.Unauthorized(
        "guest.access_ended",
        "This guest access has ended. Please contact reception.");
}

/// <summary>Asks the owner of guest access whether the request's guest token is still active (one read per request).</summary>
internal sealed class GuestAccessAuthorizationHandler(ICurrentGuest guest, IGuestAccessValidator validator) : AuthorizationHandler<GuestAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, GuestAccessRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (guest.AccessTokenId is not { } tokenId || guest.StayId is not { } stayId)
        {
            return;
        }

        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (await validator.IsActiveAsync(tokenId, stayId, cancellationToken).ConfigureAwait(false))
        {
            context.Succeed(requirement);
        }
    }
}
