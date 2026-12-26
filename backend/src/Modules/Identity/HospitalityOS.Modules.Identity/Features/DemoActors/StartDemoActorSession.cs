using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Identity.Domain.Sessions;
using HospitalityOS.Modules.Identity.Features.Common;
using HospitalityOS.Modules.Identity.Features.SwitchDemoRole;
using HospitalityOS.Modules.Identity.Infrastructure;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Identity.Features.DemoActors;

/// <summary>
/// A simulator actor's sign-in (task 3.11, ADR-0032): the demo tenant's seeded user with the role, through the same session
/// and token path as the demo role switch. Tenant-less like the switch: Platform decides first that the tenant is the hotel
/// or sibling of a live sandbox — any other tenant (a hotel's, a template) is refused before a user is looked up.
/// </summary>
internal sealed record StartDemoActorSession(TenantId Tenant, string RoleCode) : ICommand<Result<DemoActorSession>>, ITenantlessRequest;

internal sealed class StartDemoActorSessionHandler(
    IdentityDbContext db,
    DbSession session,
    IDemoSandboxAccess sandboxes,
    SessionIssuer issuer,
    ISecurityEventLog securityEvents,
    IClock clock)
    : ICommandHandler<StartDemoActorSession, Result<DemoActorSession>>
{
    public static readonly Error NotADemoTenant = Error.NotFound("demo.sandbox_not_found", "Not a live demo hotel.");

    public async Task<Result<DemoActorSession>> HandleAsync(StartDemoActorSession request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await sandboxes.IsLiveDemoTenantAsync(request.Tenant, cancellationToken)
            || await DemoUsers.FindAsync(session, request.Tenant, request.RoleCode, cancellationToken) is not var (userId, property)
            || await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken) is not { } user)
        {
            return NotADemoTenant;
        }

        await session.ActAsUserAsync(userId, cancellationToken);
        var access = await UserAccess.LoadAsync(db, userId, cancellationToken);
        var userSession = UserSession.Start(userId, request.Tenant, property, clock);
        db.Sessions.Add(userSession);
        var response = await issuer.DescribeAsync(user, userSession, access, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.DemoRoleSwitched, userId.Value, request.Tenant.Value, $"Simulator {request.RoleCode}"), cancellationToken);
        return new DemoActorSession(response.AccessToken, response.AccessTokenExpiresAt, userId.Value, property);
    }
}

/// <summary><see cref="IDemoActorSessions"/> through the dispatcher (its own tenant-less unit of work).</summary>
internal sealed class DemoActorSessions(IDispatcher dispatcher) : IDemoActorSessions
{
    public async Task<DemoActorSession?> StartAsync(TenantId demoTenant, string roleCode, CancellationToken cancellationToken)
    {
        var result = await dispatcher.SendAsync(new StartDemoActorSession(demoTenant, roleCode), cancellationToken);
        return result.IsSuccess ? result.Value : null;
    }
}
