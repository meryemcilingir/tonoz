using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Domain.Users;
using HospitalityOS.Modules.Identity.Features.Common;
using HospitalityOS.Modules.Identity.Features.GetMyPermissions;
using HospitalityOS.Modules.Identity.Features.Login;
using HospitalityOS.Modules.Identity.Features.Logout;
using HospitalityOS.Modules.Identity.Features.RefreshSession;
using HospitalityOS.Modules.Identity.Features.SelectProperty;
using HospitalityOS.Modules.Identity.Infrastructure;
using HospitalityOS.Modules.Identity.Infrastructure.Tokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Identity;

/// <summary>
/// Composition entry point of the Identity module (schema `identity`, docs/03-modules/identity.md). The only public type of the
/// module project; the host calls it, other modules never do (they use HospitalityOS.Modules.Identity.Contracts).
/// </summary>
public static class IdentityModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>IdentityDbContext</c> (schema <c>identity</c>), the password
    /// hasher, token issuing and the <see cref="IPermissionResolver"/>. Requires <c>AddPersistence()</c> and
    /// <c>AddJwtAuthentication()</c>; the Platform module provides <c>IPropertyRegistry</c>.
    /// </summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // ASP.NET Core Identity's PBKDF2 hasher (stack: "ASP.NET Core Identity"); stores and UserManager are not used (ADR-0013).
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.TryAddPlatformClock();
        services.AddScoped<AccessTokenIssuer>();
        services.AddScoped<SessionIssuer>();
        services.AddScoped<IPermissionResolver, PermissionResolver>();
        services.AddScoped<Contracts.IIdentityApi, Api.IdentityApi>();
        services.AddScoped<Contracts.IDemoActorSessions, Features.DemoActors.DemoActorSessions>();

        // Task 3.8 (ADR-0024): invitation links locate their tenant like guest links (ADR-0022); the mail queue reports
        // each invitation e-mail's delivery state back to its row.
        services.AddTenantLocator(Features.Invitations.InvitationLocator.Table);
        services.AddSingleton<IEmailDeliveryStatusSink, InvitationEmailStatusSink>();

        return services
            .AddModuleDbContext<IdentityDbContext>(IdentityDbContext.Schema)
            .AddRequestHandlers(typeof(IdentityModule).Assembly);
    }

    /// <summary>
    /// Maps the module's endpoints: the session resource <c>/api/sessions</c> (login, refresh, logout, property
    /// selection), which is exempt from permissions (ADR-0013), and the caller's own permissions <c>/api/me/permissions</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var sessions = endpoints.MapGroup(SessionHttp.RoutePrefix).WithTags("Sessions");
        LoginEndpoint.Map(sessions);
        RefreshSessionEndpoint.Map(sessions);
        LogoutEndpoint.Map(sessions);
        SelectPropertyEndpoint.Map(sessions);

        Features.Invitations.InvitationEndpoints.Map(endpoints);
        Features.PasswordReset.PasswordResetEndpoints.Map(endpoints);

        var me = endpoints.MapGroup("/api/me").WithTags("Me");
        GetMyPermissionsEndpoint.Map(me);

        // Demo role switch (task 2.10, ADR-0007): only in demo mode (T6).
        Features.SwitchDemoRole.SwitchDemoRoleEndpoint.Map(endpoints);

        return endpoints;
    }
}
