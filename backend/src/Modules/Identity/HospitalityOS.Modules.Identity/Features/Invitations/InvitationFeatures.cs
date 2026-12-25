using FluentValidation;
using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Domain.Invitations;
using HospitalityOS.Modules.Identity.Domain.Memberships;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Domain.Users;
using HospitalityOS.Modules.Identity.Features.Common;
using HospitalityOS.Modules.Identity.Infrastructure;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Identity.Features.Invitations;

/// <summary>Expected failures of invitations (codes <c>identity.*</c>), worded for the inviter or the invitee.</summary>
internal static class InvitationErrors
{
    public static readonly Error Invalid = Error.NotFound(
        "identity.invitation_invalid",
        "This invitation link is not valid any more. Ask the hotel to send you a new invitation.");

    public static readonly Error RoleNotGrantable = Error.Forbidden(
        "identity.role_not_grantable",
        "You cannot give this role: it is above your own or outside your department.");

    public static readonly Error OtherProperty = Error.Forbidden(
        "identity.invite_other_property",
        "You can only invite staff to the hotel you are working in.");

    public static readonly Error PropertyRequired = Error.BusinessRule(
        "identity.property_required",
        "Choose a hotel first, then invite staff to it.");

    public static readonly Error AlreadyMember = Error.Conflict(
        "identity.already_member",
        "This person already works in your organisation.");

    public static readonly Error NotFound = Error.NotFound("identity.invitation_not_found", "The invitation was not found.");

    public static readonly Error NotPending = Error.Conflict("identity.invitation_closed", "The invitation has already been accepted or withdrawn.");

    public static readonly Error SignInRequired = Error.Conflict(
        "identity.invitation_sign_in_required",
        "An account already exists for this e-mail. Sign in to accept the invitation.");

    public static readonly Error OtherAccount = Error.Forbidden(
        "identity.invitation_other_account",
        "This invitation is for another account. Sign in with the e-mail address it was sent to.");
}

/// <summary>
/// Who may invite whom (matrix note 1, owner 2026-12-24): OW every role but PA; GM every role but PA and OW (own
/// property); department supervisors only their department's staff role. On top of that an inviter never grants an
/// <b>administrative</b> or <b>sensitive</b> permission (<see cref="PermissionClassification"/>) they do not hold
/// themselves, and never for another property; organisation scope only by an organisation-level owner. One exception
/// (owner, 2026-12-25): the owner (OW), the accountable top of the organisation, may grant sensitive permissions they do
/// not hold (e.g. <c>guests.view-sensitive</c> with GM, FDM, REC); every such invitation writes the security event
/// <see cref="SecurityEventKinds.InvitationSensitiveGrantedByOwner"/>. Operational permissions (check-in, task
/// execution, order status) are not compared: the templates are not nested (OW cannot check in, GM does not execute
/// housekeeping tasks), and the owner chose this reading (2026-12-24). There is no night auditor role in the
/// templates; FDM would get it once one exists.
/// </summary>
internal static class InvitationRules
{
    private static readonly Dictionary<string, IReadOnlySet<string>> _grantable = new(StringComparer.Ordinal)
    {
        [SystemRoleTemplates.Owner] = SystemRoleTemplates.All.Select(role => role.Code).Where(code => code != SystemRoleTemplates.PlatformAdmin).ToHashSet(),
        [SystemRoleTemplates.GeneralManager] = SystemRoleTemplates.All.Select(role => role.Code)
            .Where(code => code is not SystemRoleTemplates.PlatformAdmin and not SystemRoleTemplates.Owner).ToHashSet(),
        [SystemRoleTemplates.FrontOfficeManager] = new HashSet<string> { SystemRoleTemplates.Receptionist },
        [SystemRoleTemplates.HousekeepingSupervisor] = new HashSet<string> { SystemRoleTemplates.Housekeeper },
        [SystemRoleTemplates.MaintenanceSupervisor] = new HashSet<string> { SystemRoleTemplates.Technician },
        [SystemRoleTemplates.FoodAndBeverageManager] = new HashSet<string> { SystemRoleTemplates.KitchenStaff, SystemRoleTemplates.Runner },
    };

    /// <summary>The roles <paramref name="assignments"/> (the inviter's, covering the property) may grant at property scope.</summary>
    public static IReadOnlyList<string> GrantableRoles(IReadOnlyCollection<RoleAssignment> assignments) =>
        GrantableRoles([.. assignments.Select(assignment => assignment.RoleCode)], SystemRoleTemplates.Find);

    /// <summary>
    /// The rule itself, over the inviter's role codes and a template lookup (tests pass templates that do not exist in
    /// the product, e.g. a GM without a sensitive permission).
    /// </summary>
    internal static IReadOnlyList<string> GrantableRoles(IReadOnlyCollection<string> inviterRoles, Func<string, RoleTemplate?> find)
    {
        var held = Held(inviterRoles, find);
        var owner = inviterRoles.Contains(SystemRoleTemplates.Owner, StringComparer.Ordinal);
        return [.. inviterRoles
            .SelectMany(code => _grantable.TryGetValue(code, out var roles) ? roles : (IEnumerable<string>)[])
            .Distinct(StringComparer.Ordinal)
            .Where(code => find(code) is { } template && template.Permissions.All(permission => held.Contains(permission) || !MustHold(permission, owner)))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>The sensitive permissions of <paramref name="roleCode"/> the inviter does not hold (only an owner gets this far with any).</summary>
    public static IReadOnlyList<string> SensitiveBeyondInviter(IReadOnlyCollection<RoleAssignment> assignments, string roleCode)
    {
        var held = Held([.. assignments.Select(assignment => assignment.RoleCode)], SystemRoleTemplates.Find);
        return [.. (SystemRoleTemplates.Find(roleCode)?.Permissions ?? [])
            .Where(permission => PermissionClassification.Of(permission) == PermissionClass.Sensitive && !held.Contains(permission))
            .Order(StringComparer.Ordinal)];
    }

    public static bool MayGrantOrganization(IReadOnlyCollection<RoleAssignment> assignments) =>
        assignments.Any(assignment => assignment is { RoleCode: SystemRoleTemplates.Owner, ScopeType: RoleScopeType.Organization });

    private static HashSet<string> Held(IReadOnlyCollection<string> inviterRoles, Func<string, RoleTemplate?> find) =>
        inviterRoles.SelectMany(code => find(code)?.Permissions ?? []).ToHashSet(StringComparer.Ordinal);

    private static bool MustHold(string permission, bool owner) => PermissionClassification.Of(permission) switch
    {
        PermissionClass.Administrative => true,
        PermissionClass.Sensitive => !owner,
        _ => false,
    };
}

internal static class InvitationAudit
{
    /// <summary>Writes one security event when the invitation grants sensitive permissions the inviter (an owner) does not hold.</summary>
    public static async Task RecordSensitiveGrantAsync(
        ISecurityEventLog securityEvents,
        IReadOnlyCollection<RoleAssignment> assignments,
        string roleCode,
        Guid inviter,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (InvitationRules.SensitiveBeyondInviter(assignments, roleCode).Count > 0)
        {
            await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.InvitationSensitiveGrantedByOwner, inviter, tenantId, roleCode), cancellationToken);
        }
    }
}

/// <summary>An invitation as the inviter sees it (no secret).</summary>
internal sealed record InvitationResponse(
    Guid Id,
    string Email,
    string RoleCode,
    string Scope,
    Guid? PropertyId,
    string Language,
    string Status,
    string EmailStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt)
{
    public static InvitationResponse From(Invitation invitation, DateTimeOffset now) => new(
        invitation.Id,
        invitation.Email,
        invitation.RoleCode,
        invitation.ScopeType.ToString(),
        invitation.ScopePropertyId?.Value,
        invitation.Language,
        invitation.Status == InvitationStatus.Pending && now >= invitation.ExpiresAt ? "Expired" : invitation.Status.ToString(),
        invitation.EmailStatus.ToString(),
        invitation.CreatedAt,
        invitation.ExpiresAt);
}

/// <summary>A new invitation and its e-mail; the e-mail (with the secret link) is queued by the endpoint after the commit.</summary>
internal sealed record IssuedInvitation(InvitationResponse Invitation, OutgoingEmail Email);

/// <summary>What the acceptance page shows for a link: the hotel, the role, and whether the e-mail already has an account.</summary>
internal sealed record InvitationPreviewResponse(string Email, string Hotel, string RoleCode, string Language, bool AccountExists, DateTimeOffset ExpiresAt);

/// <summary>The tenant and property the accepted invitation leads to (the app selects it next).</summary>
internal sealed record InvitationAcceptedResponse(Guid TenantId, Guid PropertyId);

/// <summary>The roles the caller may give at the current property, and whether organisation scope is allowed.</summary>
internal sealed record GrantableRolesResponse(IReadOnlyList<string> Roles, bool Organization);

internal static class InvitationSteps
{
    /// <summary>The caller's role assignments in the current tenant that cover the current property.</summary>
    public static async Task<List<RoleAssignment>> InviterAssignmentsAsync(IdentityDbContext db, UserId userId, PropertyId property, CancellationToken cancellationToken)
    {
        var assignments = await db.RoleAssignments.AsNoTracking().Where(assignment => assignment.UserId == userId).ToListAsync(cancellationToken);
        return [.. assignments.Where(assignment => assignment.Covers(property))];
    }

    public static async Task<OutgoingEmail> EmailAsync(Invitation invitation, string secret, IPropertyRegistry properties, StaffLinks links, EmailOptions email, CancellationToken cancellationToken)
    {
        var hotel = (await properties.GetProfileAsync(invitation.PropertyId, cancellationToken))?.Name ?? email.ProductName;
        var role = SystemRoleTemplates.Find(invitation.RoleCode)?.Name ?? invitation.RoleCode;
        return IdentityEmails.Invitation(invitation, email.ProductName, hotel, role, links.ForInvitation(secret));
    }

    /// <summary>Queues the e-mail; a full queue marks the invitation <c>Failed</c> at once (the inviter can resend).</summary>
    public static async Task<InvitationResponse> QueueAsync(IssuedInvitation issued, IMailOutbox queue, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        if (queue.TryEnqueue(issued.Email))
        {
            return issued.Invitation;
        }

        await dispatcher.SendAsync(new RecordInvitationEmailStatus(Convert.FromHexString(issued.Email.DeliveryKey), InvitationEmailStatus.Failed), cancellationToken);
        return issued.Invitation with { EmailStatus = nameof(InvitationEmailStatus.Failed) };
    }
}

// ---------- InviteStaff ----------

/// <summary>
/// Invites <paramref name="Email"/> with one role: at the current property (<paramref name="PropertyId"/> must be it), or
/// for the whole organisation (<paramref name="PropertyId"/> null; owners only). A pending invitation for the same e-mail
/// in the tenant is replaced.
/// </summary>
internal sealed record InviteStaff(string Email, string RoleCode, Guid? PropertyId, string? Language) : ICommand<Result<IssuedInvitation>>
{
    public override string ToString() => $"InviteStaff {{ Email = ***, RoleCode = {RoleCode} }}";
}

internal sealed class InviteStaffValidator : AbstractValidator<InviteStaff>
{
    public InviteStaffValidator()
    {
        RuleFor(request => request.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        RuleFor(request => request.RoleCode).NotEmpty().Must(code => SystemRoleTemplates.Find(code) is not null).WithMessage("Unknown role.");
        RuleFor(request => request.Language).Must(language => language is null || Invitation.Languages.Contains(language)).WithMessage("Language must be en or tr.");
    }
}

internal sealed class InviteStaffHandler(
    IdentityDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IPropertyRegistry properties,
    StaffLinks links,
    Microsoft.Extensions.Options.IOptions<EmailOptions> email,
    ISecurityEventLog securityEvents,
    IClock clock)
    : ICommandHandler<InviteStaff, Result<IssuedInvitation>>
{
    public async Task<Result<IssuedInvitation>> HandleAsync(InviteStaff request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } property || user.UserId is not { } inviter)
        {
            return InvitationErrors.PropertyRequired;
        }

        if (request.PropertyId is { } target && target != property.Value)
        {
            return InvitationErrors.OtherProperty;
        }

        var assignments = await InvitationSteps.InviterAssignmentsAsync(db, inviter, property, cancellationToken);
        var organization = request.PropertyId is null;
        if (!InvitationRules.GrantableRoles(assignments).Contains(request.RoleCode, StringComparer.Ordinal)
            || (organization && !InvitationRules.MayGrantOrganization(assignments)))
        {
            await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.InvitationRefused, inviter.Value, tenant.TenantId?.Value, "role_not_grantable"), cancellationToken);
            return InvitationErrors.RoleNotGrantable;
        }

        var normalized = User.NormalizeEmail(request.Email);
        var existing = await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.NormalizedEmail == normalized, cancellationToken);
        if (existing is not null && await db.Memberships.AnyAsync(membership => membership.UserId == existing.Id, cancellationToken))
        {
            return InvitationErrors.AlreadyMember;
        }

        var now = clock.UtcNow;
        var pending = await db.Invitations.Where(invitation => invitation.NormalizedEmail == normalized && invitation.Status == InvitationStatus.Pending).ToListAsync(cancellationToken);
        foreach (var previous in pending)
        {
            previous.Replace(now);
        }

        var tenantId = tenant.RequireTenantId();
        var (issued, secret) = Invitation.Issue(
            tenantId,
            property,
            request.Email,
            request.RoleCode,
            organization ? RoleScopeType.Organization : RoleScopeType.Property,
            organization ? tenantId.Value : property.Value,
            request.Language ?? "en",
            inviter,
            now);
        db.Invitations.Add(issued);
        await db.SaveChangesAsync(cancellationToken);
        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.InvitationCreated, inviter.Value, tenantId.Value, request.RoleCode), cancellationToken);
        await InvitationAudit.RecordSensitiveGrantAsync(securityEvents, assignments, request.RoleCode, inviter.Value, tenantId.Value, cancellationToken);
        return new IssuedInvitation(InvitationResponse.From(issued, now), await InvitationSteps.EmailAsync(issued, secret, properties, links, email.Value, cancellationToken));
    }
}

// ---------- ResendInvitation ----------

/// <summary>A new link for a pending (or expired) invitation: the old link stops working, the e-mail is sent again.</summary>
internal sealed record ResendInvitation(Guid Id) : ICommand<Result<IssuedInvitation>>;

internal sealed class ResendInvitationHandler(
    IdentityDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IPropertyRegistry properties,
    StaffLinks links,
    Microsoft.Extensions.Options.IOptions<EmailOptions> email,
    ISecurityEventLog securityEvents,
    IClock clock)
    : ICommandHandler<ResendInvitation, Result<IssuedInvitation>>
{
    public async Task<Result<IssuedInvitation>> HandleAsync(ResendInvitation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } property || user.UserId is not { } inviter)
        {
            return InvitationErrors.PropertyRequired;
        }

        var invitation = await db.Invitations.SingleOrDefaultAsync(candidate => candidate.Id == request.Id && candidate.PropertyId == property, cancellationToken);
        if (invitation is null)
        {
            return InvitationErrors.NotFound;
        }

        if (invitation.Status != InvitationStatus.Pending)
        {
            return InvitationErrors.NotPending;
        }

        // The same rules as a new invitation: a resend never grants what the caller could not grant now.
        var assignments = await InvitationSteps.InviterAssignmentsAsync(db, inviter, property, cancellationToken);
        if (!InvitationRules.GrantableRoles(assignments).Contains(invitation.RoleCode, StringComparer.Ordinal)
            || (invitation.ScopeType == RoleScopeType.Organization && !InvitationRules.MayGrantOrganization(assignments)))
        {
            return InvitationErrors.RoleNotGrantable;
        }

        var now = clock.UtcNow;
        invitation.Replace(now);
        var (issued, secret) = Invitation.Issue(
            invitation.TenantId,
            invitation.PropertyId,
            invitation.Email,
            invitation.RoleCode,
            invitation.ScopeType,
            invitation.ScopeId,
            invitation.Language,
            inviter,
            now);
        db.Invitations.Add(issued);
        await db.SaveChangesAsync(cancellationToken);
        await InvitationAudit.RecordSensitiveGrantAsync(securityEvents, assignments, issued.RoleCode, inviter.Value, issued.TenantId.Value, cancellationToken);
        return new IssuedInvitation(InvitationResponse.From(issued, now), await InvitationSteps.EmailAsync(issued, secret, properties, links, email.Value, cancellationToken));
    }
}

// ---------- RevokeInvitation ----------

internal sealed record RevokeInvitation(Guid Id) : ICommand<Result>;

internal sealed class RevokeInvitationHandler(IdentityDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<RevokeInvitation, Result>
{
    public async Task<Result> HandleAsync(RevokeInvitation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invitation = await db.Invitations.SingleOrDefaultAsync(candidate => candidate.Id == request.Id && candidate.PropertyId == tenant.PropertyId, cancellationToken);
        if (invitation is null)
        {
            return InvitationErrors.NotFound;
        }

        invitation.Revoke(clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---------- ListInvitations / GetGrantableRoles ----------

/// <summary>The invitations sent from the current property, newest first (replaced ones left out).</summary>
internal sealed record ListInvitations : IQuery<Result<IReadOnlyList<InvitationResponse>>>;

internal sealed class ListInvitationsHandler(IdentityDbContext db, ITenantContext tenant, IClock clock) : IQueryHandler<ListInvitations, Result<IReadOnlyList<InvitationResponse>>>
{
    public async Task<Result<IReadOnlyList<InvitationResponse>>> HandleAsync(ListInvitations request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var invitations = await db.Invitations.AsNoTracking()
            .Where(invitation => invitation.PropertyId == tenant.PropertyId && invitation.Status != InvitationStatus.Replaced)
            .OrderByDescending(invitation => invitation.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);
        return invitations.Select(invitation => InvitationResponse.From(invitation, now)).ToList();
    }
}

internal sealed record GetGrantableRoles : IQuery<Result<GrantableRolesResponse>>;

internal sealed class GetGrantableRolesHandler(IdentityDbContext db, ITenantContext tenant, ICurrentUser user) : IQueryHandler<GetGrantableRoles, Result<GrantableRolesResponse>>
{
    public async Task<Result<GrantableRolesResponse>> HandleAsync(GetGrantableRoles request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } property || user.UserId is not { } userId)
        {
            return new GrantableRolesResponse([], false);
        }

        var assignments = await InvitationSteps.InviterAssignmentsAsync(db, userId, property, cancellationToken);
        return new GrantableRolesResponse(InvitationRules.GrantableRoles(assignments), InvitationRules.MayGrantOrganization(assignments));
    }
}

// ---------- PreviewInvitation (anonymous, located) ----------

internal sealed record PreviewInvitation(string Token) : IQuery<Result<InvitationPreviewResponse>>;

internal sealed class PreviewInvitationHandler(IdentityDbContext db, IPropertyRegistry properties, IClock clock) : IQueryHandler<PreviewInvitation, Result<InvitationPreviewResponse>>
{
    public async Task<Result<InvitationPreviewResponse>> HandleAsync(PreviewInvitation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await OpenAsync(db, request.Token, clock.UtcNow, cancellationToken) is not { } invitation)
        {
            return InvitationErrors.Invalid;
        }

        var exists = await db.Users.AnyAsync(candidate => candidate.NormalizedEmail == invitation.NormalizedEmail, cancellationToken);
        var hotel = (await properties.GetProfileAsync(invitation.PropertyId, cancellationToken))?.Name ?? string.Empty;
        return new InvitationPreviewResponse(invitation.Email, hotel, invitation.RoleCode, invitation.Language, exists, invitation.ExpiresAt);
    }

    /// <summary>The open invitation with <paramref name="secret"/> in the located tenant (tracked), else null.</summary>
    public static async Task<Invitation?> OpenAsync(IdentityDbContext db, string secret, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length > GuestSecret.MaxLength)
        {
            return null;
        }

        var hash = GuestSecret.Hash(secret);
        var invitation = await db.Invitations.SingleOrDefaultAsync(candidate => candidate.TokenHash == hash, cancellationToken);
        return invitation is not null && invitation.IsOpen(now) ? invitation : null;
    }
}

// ---------- AcceptInvitation (anonymous, new e-mails only) ----------

/// <summary>
/// A new e-mail accepts: a user with this name and password, an active membership and the invited role. An e-mail that
/// already has an account is sent to sign in (the login is the only place a password is checked, owner 2026-12-24).
/// </summary>
internal sealed record AcceptInvitation(string Token, string DisplayName, string Password) : ICommand<Result<InvitationAcceptedResponse>>
{
    public override string ToString() => "AcceptInvitation { Token = ***, Password = *** }";
}

internal sealed class AcceptInvitationValidator : AbstractValidator<AcceptInvitation>
{
    public AcceptInvitationValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(GuestSecret.MaxLength);
        RuleFor(request => request.DisplayName).NotEmpty().MaximumLength(User.DisplayNameMaxLength);
        RuleFor(request => request.Password).NotEmpty().MinimumLength(PasswordRules.MinLength).MaximumLength(PasswordRules.MaxLength);
    }
}

internal sealed class AcceptInvitationHandler(
    IdentityDbContext db,
    IPasswordHasher<User> hasher,
    ISecurityEventLog securityEvents,
    IClock clock)
    : ICommandHandler<AcceptInvitation, Result<InvitationAcceptedResponse>>
{
    public async Task<Result<InvitationAcceptedResponse>> HandleAsync(AcceptInvitation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;
        if (await PreviewInvitationHandler.OpenAsync(db, request.Token, now, cancellationToken) is not { } invitation)
        {
            return InvitationErrors.Invalid;
        }

        if (await db.Users.AnyAsync(candidate => candidate.NormalizedEmail == invitation.NormalizedEmail, cancellationToken))
        {
            return InvitationErrors.SignInRequired;
        }

        var user = User.Create(invitation.Email, request.DisplayName, invitation.Language, clock);
        user.SetPasswordHash(hasher.HashPassword(user, request.Password));
        db.Users.Add(user);
        var accepted = InvitationAcceptance.Accept(db, invitation, user.Id, clock);
        // Two acceptances at once: the unique e-mail and membership indexes let only one commit.
        await db.SaveChangesAsync(cancellationToken);
        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.InvitationAccepted, user.Id.Value, invitation.TenantId.Value, "new_account"), cancellationToken);
        return accepted;
    }
}

// ---------- AcceptInvitationAsCurrentUser (signed in) ----------

/// <summary>A signed-in user accepts an invitation sent to their own e-mail; another account's invitation is refused.</summary>
internal sealed record AcceptInvitationAsCurrentUser(string Token, UserId UserId) : ICommand<Result<InvitationAcceptedResponse>>
{
    public override string ToString() => "AcceptInvitationAsCurrentUser { Token = *** }";
}

internal sealed class AcceptInvitationAsCurrentUserHandler(IdentityDbContext db, ISecurityEventLog securityEvents, IClock clock)
    : ICommandHandler<AcceptInvitationAsCurrentUser, Result<InvitationAcceptedResponse>>
{
    public async Task<Result<InvitationAcceptedResponse>> HandleAsync(AcceptInvitationAsCurrentUser request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await PreviewInvitationHandler.OpenAsync(db, request.Token, clock.UtcNow, cancellationToken) is not { } invitation)
        {
            return InvitationErrors.Invalid;
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == request.UserId, cancellationToken);
        if (user is not { IsActive: true })
        {
            return IdentityErrors.SessionInvalid;
        }

        if (user.NormalizedEmail != invitation.NormalizedEmail)
        {
            await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.InvitationRefused, user.Id.Value, invitation.TenantId.Value, "other_account"), cancellationToken);
            return InvitationErrors.OtherAccount;
        }

        if (await db.Memberships.AnyAsync(membership => membership.UserId == user.Id, cancellationToken))
        {
            return InvitationErrors.AlreadyMember;
        }

        var accepted = InvitationAcceptance.Accept(db, invitation, user.Id, clock);
        await db.SaveChangesAsync(cancellationToken);
        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.InvitationAccepted, user.Id.Value, invitation.TenantId.Value, "existing_account"), cancellationToken);
        return accepted;
    }
}

internal static class InvitationAcceptance
{
    /// <summary>The membership and the invited role in the invitation's tenant; the invitation closes (not saved).</summary>
    public static InvitationAcceptedResponse Accept(IdentityDbContext db, Invitation invitation, UserId userId, IClock clock)
    {
        db.Memberships.Add(Membership.Create(invitation.TenantId, userId, clock));
        db.RoleAssignments.Add(invitation.ScopePropertyId is { } property
            ? RoleAssignment.ForProperty(invitation.TenantId, property, userId, invitation.RoleCode, clock)
            : RoleAssignment.ForOrganization(invitation.TenantId, userId, invitation.RoleCode, clock));
        invitation.Accept(userId, clock.UtcNow);
        return new InvitationAcceptedResponse(invitation.TenantId.Value, (invitation.ScopePropertyId ?? invitation.PropertyId).Value);
    }
}

/// <summary>The invitation table as a tenant locator (ADR-0024, the ADR-0022 pattern).</summary>
internal static class InvitationLocator
{
    public const string Name = "identity.invitation";

    public static readonly TenantLocatorTable Table = new(Name, IdentityDbContext.Schema, "invitations", "token_hash");
}

// ---------- Endpoints ----------

internal sealed record InviteStaffBody(string Email, string RoleCode, Guid? PropertyId, string? Language);

internal sealed record InvitationTokenBody(string Token);

internal sealed record AcceptInvitationBody(string Token, string DisplayName, string Password);

internal static class InvitationEndpoints
{
    private const string AnonymousEntry = "Invitation entry (ADR-0024): the invitee proves the link's secret; the tenant is located from it, rate-limited per IP";

    private const string SignedInEntry = "Invitation acceptance by a signed-in user (ADR-0024): the link's secret locates the tenant, the e-mail must be the user's";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var invitations = endpoints.MapGroup("/api/invitations").WithTags("Invitations");

        invitations.MapPost(
                string.Empty,
                async Task<Results<Created<InvitationResponse>, ProblemHttpResult>> (InviteStaffBody body, IDispatcher dispatcher, IMailOutbox queue, CancellationToken cancellationToken) =>
                {
                    var result = await dispatcher.SendAsync(new InviteStaff(body.Email, body.RoleCode, body.PropertyId, body.Language), cancellationToken);
                    if (result.IsFailure)
                    {
                        return result.Error.ToProblem();
                    }

                    var invitation = await InvitationSteps.QueueAsync(result.Value, queue, dispatcher, cancellationToken);
                    return TypedResults.Created($"/api/invitations/{invitation.Id}", invitation);
                })
            .WithName("InviteStaff")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Staff.Invite);

        invitations.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListInvitations(), cancellationToken)).ToHttpResult())
            .WithName("ListInvitations")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Staff.Invite);

        invitations.MapGet(
                "/grantable-roles",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new GetGrantableRoles(), cancellationToken)).ToHttpResult())
            .WithName("GetGrantableRoles")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Staff.Invite);

        invitations.MapPost(
                "/{id:guid}/resend",
                async Task<Results<Ok<InvitationResponse>, ProblemHttpResult>> (Guid id, IDispatcher dispatcher, IMailOutbox queue, CancellationToken cancellationToken) =>
                {
                    var result = await dispatcher.SendAsync(new ResendInvitation(id), cancellationToken);
                    return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(await InvitationSteps.QueueAsync(result.Value, queue, dispatcher, cancellationToken));
                })
            .WithName("ResendInvitation")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Staff.Invite);

        invitations.MapDelete(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.SendAsync(new RevokeInvitation(id), cancellationToken)).ToHttpResult())
            .WithName("RevokeInvitation")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Staff.Invite);

        invitations.MapPost(
                "/lookup",
                async Task<Results<Ok<InvitationPreviewResponse>, ProblemHttpResult>> (InvitationTokenBody body, ITenantLocator locator, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    SessionHttp.NoStore(http);
                    if (!await EnterAsync(locator, body.Token, cancellationToken))
                    {
                        return InvitationErrors.Invalid.ToProblem();
                    }

                    return (await dispatcher.QueryAsync(new PreviewInvitation(body.Token), cancellationToken)).ToHttpResult();
                })
            .WithName("PreviewInvitation")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.InvitationEntries)
            .AllowAnonymousWithoutPermission(AnonymousEntry);

        invitations.MapPost(
                "/acceptances",
                async Task<Results<Ok<InvitationAcceptedResponse>, ProblemHttpResult>> (AcceptInvitationBody body, ITenantLocator locator, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    SessionHttp.NoStore(http);
                    if (!await EnterAsync(locator, body.Token, cancellationToken))
                    {
                        return InvitationErrors.Invalid.ToProblem();
                    }

                    return (await dispatcher.SendAsync(new AcceptInvitation(body.Token, body.DisplayName, body.Password), cancellationToken)).ToHttpResult();
                })
            .WithName("AcceptInvitation")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.InvitationEntries)
            .AllowAnonymousWithoutPermission(AnonymousEntry);

        // The caller is signed in (any tenant, or none): the invitation's tenant comes from the link, in a scope of its own,
        // so the token's tenant never decides where the membership is written.
        invitations.MapPost(
                "/acceptances/current-user",
                async Task<Results<Ok<InvitationAcceptedResponse>, ProblemHttpResult>> (InvitationTokenBody body, ICurrentUser user, IServiceScopeFactory scopes, HttpContext http, CancellationToken cancellationToken) =>
                {
                    SessionHttp.NoStore(http);
                    if (user.UserId is not { } userId)
                    {
                        return IdentityErrors.SessionInvalid.ToProblem();
                    }

                    await using var scope = scopes.CreateAsyncScope();
                    var services = scope.ServiceProvider;
                    if (!await EnterAsync(services.GetRequiredService<ITenantLocator>(), body.Token, cancellationToken))
                    {
                        return InvitationErrors.Invalid.ToProblem();
                    }

                    return (await services.GetRequiredService<IDispatcher>().SendAsync(new AcceptInvitationAsCurrentUser(body.Token, userId), cancellationToken)).ToHttpResult();
                })
            .WithName("AcceptInvitationAsCurrentUser")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.InvitationEntries)
            .RequireAuthenticatedWithoutPermission(SignedInEntry);
    }

    private static async Task<bool> EnterAsync(ITenantLocator locator, string? token, CancellationToken cancellationToken) =>
        !string.IsNullOrEmpty(token) && token.Length <= GuestSecret.MaxLength && await locator.EnterAsync(InvitationLocator.Name, GuestSecret.Hash(token), cancellationToken);
}
