using FluentValidation;
using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Domain.Sessions;
using HospitalityOS.Modules.Identity.Features.Common;
using HospitalityOS.Modules.Identity.Infrastructure;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalityOS.Modules.Identity.Features.SwitchDemoRole;

/// <summary>The roles of the demo's role bar and the system role each one signs in as.</summary>
internal static class DemoRoles
{
    public static readonly IReadOnlyDictionary<string, string> Codes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Receptionist"] = SystemRoleTemplates.Receptionist,
        ["FrontOfficeManager"] = SystemRoleTemplates.FrontOfficeManager,
        ["Housekeeper"] = SystemRoleTemplates.Housekeeper,
        ["Technician"] = SystemRoleTemplates.Technician,
        ["Manager"] = SystemRoleTemplates.GeneralManager,

        // v0.2 (task 3.12): the kitchen, the runner, the F&B manager and the housekeeping supervisor for the new presets.
        ["Kitchen"] = SystemRoleTemplates.KitchenStaff,
        ["Runner"] = SystemRoleTemplates.Runner,
        ["FoodAndBeverageManager"] = SystemRoleTemplates.FoodAndBeverageManager,
        ["HousekeepingSupervisor"] = SystemRoleTemplates.HousekeepingSupervisor,

        // Task 3.13: the maintenance supervisor, whom a maintenance request's first escalation tells (F-7 E2E). Not on the
        // role bar; the Broken AC scenario signs in as this user too.
        ["MaintenanceSupervisor"] = SystemRoleTemplates.MaintenanceSupervisor,
    };

    public const string Hotel = "Hotel";
    public const string Sibling = "Sibling";
}

/// <summary>
/// Demo role switch (ADR-0007, rule T6): signs the visitor in as the sandbox's seeded user with the role, through the
/// real session and token path — a session row and a real access token for that user's tenant and property, so the
/// permission system is the real one (a housekeeper genuinely cannot open a folio). No refresh token: several roles are
/// open at once in one browser (the demo panels), and they renew by switching again with the sandbox's demo token.
/// Tenant-less like the sign-in flow it belongs to (ADR-0013 §10): the demo token, verified by Platform, decides the
/// tenant; only then is the user looked up in that tenant's context.
/// </summary>
internal sealed record SwitchDemoRole(Guid SandboxId, string? DemoToken, string Role, string Hotel) : ICommand<Result<SessionResponse>>, ITenantlessRequest
{
    public override string ToString() => $"SwitchDemoRole {{ SandboxId = {SandboxId}, DemoToken = ***, Role = {Role}, Hotel = {Hotel} }}";
}

internal sealed class SwitchDemoRoleValidator : AbstractValidator<SwitchDemoRole>
{
    public SwitchDemoRoleValidator()
    {
        // Role and hotel are checked by the handler after the sandbox: someone else's sandbox answers 404 whatever the body.
        RuleFor(request => request.SandboxId).NotEmpty();
    }
}

internal sealed class SwitchDemoRoleHandler(
    IdentityDbContext db,
    DbSession session,
    IDemoSandboxAccess sandboxes,
    SessionIssuer issuer,
    ISecurityEventLog securityEvents,
    IClock clock)
    : ICommandHandler<SwitchDemoRole, Result<SessionResponse>>
{
    public static readonly Error SandboxNotFound = Error.NotFound("demo.sandbox_not_found", "This demo hotel no longer exists. Start a new one.");

    public static readonly Error InvalidRole = Error.Validation(
        "demo.invalid_role",
        "Choose Receptionist, FrontOfficeManager, Housekeeper, HousekeepingSupervisor, Technician, Kitchen, Runner, FoodAndBeverageManager or Manager, in the Hotel or its Sibling.");

    public async Task<Result<SessionResponse>> HandleAsync(SwitchDemoRole request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await sandboxes.VerifyAsync(request.SandboxId, request.DemoToken, cancellationToken) is not { } grant)
        {
            return SandboxNotFound;
        }

        if (!DemoRoles.Codes.TryGetValue(request.Role ?? string.Empty, out var roleCode) || request.Hotel is not (DemoRoles.Hotel or DemoRoles.Sibling))
        {
            return InvalidRole;
        }

        var tenant = request.Hotel == DemoRoles.Sibling ? grant.Sibling : grant.Hotel;
        if (await DemoUsers.FindAsync(session, tenant, roleCode, cancellationToken) is not var (userId, property))
        {
            return SandboxNotFound;
        }

        if (await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken) is not { } user)
        {
            return SandboxNotFound;
        }

        await session.ActAsUserAsync(userId, cancellationToken);
        var access = await UserAccess.LoadAsync(db, userId, cancellationToken);
        var userSession = UserSession.Start(userId, tenant, property, clock);
        db.Sessions.Add(userSession);
        var response = await issuer.DescribeAsync(user, userSession, access, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.DemoRoleSwitched, userId.Value, tenant.Value, request.Role), cancellationToken);
        return response;
    }
}

/// <summary>The seeded users of a demo tenant (the role switch and the simulator's actors, task 3.11).</summary>
internal static class DemoUsers
{
    /// <summary>
    /// The seeded user with the role at a property of the demo tenant, read in that tenant's RLS context (set for this
    /// one statement batch and cleared again, so the rest of the unit of work stays tenant-less). The user row is
    /// key-share locked: a sandbox reset running at the same time either waits for this sign-in to commit (and then
    /// deletes its session too) or has already deleted the user, and the switch answers 404 instead of failing.
    /// </summary>
    public static async Task<(UserId User, PropertyId Property)?> FindAsync(DbSession session, TenantId tenant, string roleCode, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant::text, true);
            SELECT a.user_id, a.scope_id FROM identity.role_assignments a
            JOIN identity.users u ON u.id = a.user_id
            WHERE a.tenant_id = @tenant AND a.role_code = @role AND a.scope_type = 'Property'
            ORDER BY a.created_at, a.id LIMIT 1
            FOR KEY SHARE OF u;
            SELECT set_config('app.tenant_id', '', true);
            """,
            session.Connection,
            session.CurrentTransaction);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("role", roleCode);
        (UserId, PropertyId)? found = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.NextResultAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                found = (new UserId(reader.GetGuid(0)), new PropertyId(reader.GetGuid(1)));
            }
        }

        return found;
    }
}
