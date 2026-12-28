namespace HospitalityOS.BuildingBlocks.Auditing;

/// <summary>
/// Security events that happen outside a tenant's unit of work — sign-in, refresh-token reuse, demo sandboxes
/// (security-and-authorization.md §7, task 2.9). Written to <c>audit.security_events</c>: append-only, insert-only for
/// the application role, with the client's IP, user agent and correlation id. No e-mail address or other personal data
/// beyond the user id is stored.
/// </summary>
public interface ISecurityEventLog
{
    /// <summary>Records <paramref name="securityEvent"/> on its own connection, independent of the caller's transaction.</summary>
    Task RecordAsync(SecurityEvent securityEvent, CancellationToken cancellationToken);
}

/// <summary>
/// One security event. <paramref name="Kind"/> is one of <see cref="SecurityEventKinds"/>; <paramref name="Outcome"/> a
/// short machine-readable reason (e.g. <c>wrong_password</c>), never free text from the request.
/// </summary>
public sealed record SecurityEvent(string Kind, Guid? UserId = null, Guid? TenantId = null, string? Outcome = null);

public static class SecurityEventKinds
{
    public const string LoginSucceeded = "login.succeeded";
    public const string LoginFailed = "login.failed";
    public const string RefreshTokenReused = "session.refresh_token_reused";
    public const string DemoSandboxCreated = "demo.sandbox_created";
    public const string DemoSandboxDeleted = "demo.sandbox_deleted";
    public const string DemoRoleSwitched = "demo.role_switched";
    public const string InvitationCreated = "invitation.created";
    public const string InvitationAccepted = "invitation.accepted";
    public const string InvitationRefused = "invitation.refused";

    /// <summary>An owner's invitation grants a sensitive permission the owner does not hold (matrix note 1); the outcome is the role code.</summary>
    public const string InvitationSensitiveGrantedByOwner = "invitation.sensitive_permission_granted_via_owner_invite";
    public const string PasswordResetRequested = "password_reset.requested";
    public const string PasswordResetCompleted = "password_reset.completed";

    /// <summary>
    /// A general manager granted a recovery credit above the property's correction limit without a second approval (owner,
    /// 2026-12-28); the outcome is <c>above_limit</c> or <c>above_owner_alert</c> (the owner is notified too).
    /// </summary>
    public const string RecoveryCreditSelfApproved = "recovery.credit_self_approved_above_limit";

    /// <summary>Task 5.9: the guest profiles were exported as CSV (personal data leaves the system; the count as outcome).</summary>
    public const string GuestsExported = "guests.exported";
}
