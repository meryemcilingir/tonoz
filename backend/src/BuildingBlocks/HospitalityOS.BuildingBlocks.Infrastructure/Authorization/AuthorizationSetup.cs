using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Authorization;

public static class AuthorizationSetup
{
    /// <summary>
    /// Authorization for the API: a fail-closed fallback policy (authenticated + tenant context) for anything without
    /// its own rule, the tenant and permission handlers, and ProblemDetails answers (401 <c>auth.unauthenticated</c>,
    /// 403 <c>tenant.context_missing</c> or <c>auth.permission_denied</c>). Requires an <c>IPermissionResolver</c>
    /// (Identity module). Pair with <c>UseAuthorization()</c> right after <c>UseTenantContext()</c>.
    /// </summary>
    public static IServiceCollection AddHospitalityAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorization(options => options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(TenantContextRequirement.Instance)
            .Build());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, TenantContextAuthorizationHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionAuthorizationHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, GuestAccessAuthorizationHandler>());
        services.Replace(ServiceDescriptor.Singleton<IAuthorizationMiddlewareResultHandler, ProblemDetailsAuthorizationResultHandler>());

        return services;
    }
}

/// <summary>
/// Answers authorization failures with the API's ProblemDetails shape. A missing tenant wins over a missing permission
/// (the permission cannot be judged without a tenant). Everything else (challenge → 401, other forbids) keeps the
/// default behaviour, whose empty responses are turned into ProblemDetails by the status code pages.
/// </summary>
internal sealed class ProblemDetailsAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Forbidden && authorizeResult.AuthorizationFailure is { } failure)
        {
            if (failure.FailedRequirements.OfType<TenantContextRequirement>().Any())
            {
                return TenantErrors.ContextMissing.ToProblem().ExecuteAsync(context);
            }

            if (failure.FailedRequirements.OfType<GuestAccessRequirement>().Any())
            {
                // The JWT is fine but the access behind it ended: the guest app tries its device token once more, then
                // shows "please contact reception".
                return GuestAuthorizationErrors.AccessEnded.ToProblem().ExecuteAsync(context);
            }

            if (failure.FailedRequirements.OfType<PermissionRequirement>().Any())
            {
                return AuthorizationErrors.PermissionDenied.ToProblem().ExecuteAsync(context);
            }
        }

        return _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
