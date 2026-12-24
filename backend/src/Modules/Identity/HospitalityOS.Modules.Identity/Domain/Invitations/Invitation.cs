using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Domain.Users;

namespace HospitalityOS.Modules.Identity.Domain.Invitations;

/// <summary>Delivery state of the invitation e-mail (the mail queue's status, ADR-0024).</summary>
internal enum InvitationEmailStatus
{
    Queued,
    Sent,
    Failed,
}

internal enum InvitationStatus
{
    Pending,
    Accepted,
    Revoked,

    /// <summary>A newer invitation for the same e-mail in the tenant (or a resend) took its place.</summary>
    Replaced,
}

/// <summary>
/// An invitation to join a tenant with one role (entities.md, task 3.8, ADR-0024). Tenant-scoped (forced RLS); the link's
/// secret is 256 random bits stored only as SHA-256, single use, valid for <see cref="Lifetime"/>. <see cref="PropertyId"/>
/// is the property the invitation was sent from (the tenant locator's pair); the role's scope is
/// <see cref="ScopeType"/>/<see cref="ScopeId"/>. <see cref="EmailStatus"/> is the delivery state of the e-mail, for the
/// "e-mail failed, resend" hint.
/// </summary>
internal sealed class Invitation
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public const int LanguageMaxLength = 8;

    public static readonly IReadOnlyList<string> Languages = ["en", "tr"];

    private Invitation()
    {
        Email = string.Empty;
        NormalizedEmail = string.Empty;
        RoleCode = string.Empty;
        Language = "en";
        TokenHash = [];
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string Email { get; private set; }

    public string NormalizedEmail { get; private set; }

    public string RoleCode { get; private set; }

    public RoleScopeType ScopeType { get; private set; }

    public Guid ScopeId { get; private set; }

    /// <summary>Language of the e-mail and the acceptance page (<c>en</c>, <c>tr</c>).</summary>
    public string Language { get; private set; }

    public byte[] TokenHash { get; private set; }

    public UserId InvitedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public InvitationStatus Status { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public UserId? AcceptedBy { get; private set; }

    public InvitationEmailStatus EmailStatus { get; private set; }

    public DateTimeOffset EmailStatusAt { get; private set; }

    /// <summary>A new invitation; the returned secret goes into the e-mail's link once and is never stored.</summary>
    public static (Invitation Invitation, string Secret) Issue(
        TenantId tenantId,
        PropertyId propertyId,
        string email,
        string roleCode,
        RoleScopeType scopeType,
        Guid scopeId,
        string language,
        UserId invitedBy,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var secret = GuestSecret.New(GuestSecret.AccessTokenBytes);
        var invitation = new Invitation
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            Email = email.Trim(),
            NormalizedEmail = User.NormalizeEmail(email),
            RoleCode = roleCode,
            ScopeType = scopeType,
            ScopeId = scopeId,
            Language = Languages.Contains(language) ? language : "en",
            TokenHash = GuestSecret.Hash(secret),
            InvitedBy = invitedBy,
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
            Status = InvitationStatus.Pending,
            EmailStatus = InvitationEmailStatus.Queued,
            EmailStatusAt = now,
        };
        return (invitation, secret);
    }

    public bool IsOpen(DateTimeOffset now) => Status == InvitationStatus.Pending && now < ExpiresAt;

    /// <summary>The role covers this property (organisation scope covers every property of the tenant).</summary>
    public PropertyId? ScopePropertyId => ScopeType == RoleScopeType.Property ? new PropertyId(ScopeId) : null;

    public void Accept(UserId user, DateTimeOffset now)
    {
        EnsureOpen(now);
        Status = InvitationStatus.Accepted;
        AcceptedBy = user;
        ClosedAt = now;
    }

    public void Revoke(DateTimeOffset now) => Close(InvitationStatus.Revoked, now);

    public void Replace(DateTimeOffset now) => Close(InvitationStatus.Replaced, now);

    public void RecordEmail(InvitationEmailStatus status, DateTimeOffset now)
    {
        EmailStatus = status;
        EmailStatusAt = now;
    }

    private void Close(InvitationStatus status, DateTimeOffset now)
    {
        if (Status == InvitationStatus.Pending)
        {
            Status = status;
            ClosedAt = now;
        }
    }

    private void EnsureOpen(DateTimeOffset now)
    {
        if (!IsOpen(now))
        {
            throw new InvalidOperationException("The invitation is not open.");
        }
    }
}
