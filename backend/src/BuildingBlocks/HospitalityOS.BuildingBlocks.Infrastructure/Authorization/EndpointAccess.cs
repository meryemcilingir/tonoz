using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Authorization;

/// <summary>The one permission an endpoint declares (security-and-authorization.md §2).</summary>
public sealed record PermissionMetadata(string Permission);

/// <summary>
/// An endpoint that deliberately declares no permission, with the reason. Only infrastructure probes and the sign-in
/// flow (ADR-0013) carry it; a test pins the list, and the tenant isolation suite reports it.
/// </summary>
public sealed record PermissionExemptionMetadata(string Reason);

/// <summary>How endpoints declare their access rule. Every endpoint uses exactly one of these (checked at startup).</summary>
public static class EndpointAccess
{
    /// <summary>
    /// Authenticated caller whose effective permissions contain <paramref name="permission"/>. Tenant permissions also
    /// require a tenant context (403 <c>tenant.context_missing</c>); <c>platform.*</c> permissions do not.
    /// </summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser();
        if (!Permissions.IsPlatformPermission(permission))
        {
            policy.AddRequirements(TenantContextRequirement.Instance);
        }

        policy.AddRequirements(new PermissionRequirement(permission));

        builder.WithMetadata(new PermissionMetadata(permission));
        return builder.RequireAuthorization(policy.Build());
    }

    /// <summary>
    /// A guest with an active guest access token (ADR-0022) and a tenant context, for a guest endpoint under
    /// <c>/api/guest</c>. Guests hold every <see cref="GuestCapabilities"/> entry for their own stay; the endpoint names the
    /// one it needs. Staff tokens are not accepted on the guest surface.
    /// </summary>
    public static TBuilder RequireGuestCapability<TBuilder>(this TBuilder builder, string capability)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var policy = new AuthorizationPolicyBuilder(Security.GuestAuthentication.Scheme)
            .RequireAuthenticatedUser()
            .RequireClaim(Security.GuestAuthentication.TypeClaim, Security.GuestAuthentication.GuestType)
            .AddRequirements(TenantContextRequirement.Instance)
            .AddRequirements(new GuestAccessRequirement(capability))
            .Build();

        builder.WithMetadata(new GuestCapabilityMetadata(capability));
        return builder.RequireAuthorization(policy);
    }

    /// <summary>Anonymous access without a permission: infrastructure probes and the anonymous sign-in endpoints.</summary>
    public static TBuilder AllowAnonymousWithoutPermission<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        builder.WithMetadata(new PermissionExemptionMetadata(reason));
        return builder.AllowAnonymous();
    }

    /// <summary>
    /// An authenticated caller with a tenant context and no single permission: only for realtime hubs, whose group
    /// membership is derived per connection from the caller's permissions (realtime.md §3).
    /// </summary>
    public static TBuilder RequireTenantWithoutPermission<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        builder.WithMetadata(new PermissionExemptionMetadata(reason));
        return builder.RequireAuthorization(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(TenantContextRequirement.Instance)
            .Build());
    }

    /// <summary>
    /// Any authenticated caller, with or without a tenant, and no permission: only for the sign-in flow (property
    /// selection), whose handler checks memberships and role assignments itself, and for the caller's own permission
    /// set (<c>GET /api/me/permissions</c>).
    /// </summary>
    public static TBuilder RequireAuthenticatedWithoutPermission<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        builder.WithMetadata(new PermissionExemptionMetadata(reason));
        return builder.RequireAuthorization(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    }
}
