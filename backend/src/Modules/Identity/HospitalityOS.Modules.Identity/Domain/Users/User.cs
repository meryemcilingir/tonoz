using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Time;

namespace HospitalityOS.Modules.Identity.Domain.Users;

/// <summary>
/// A staff login (docs/02-domain/entities.md, Identity). Global, not tenant-scoped: one person signs in once and may be
/// a member of several tenants (ADR-0013). The table has no tenant and no RLS; only the Identity module reads it.
/// </summary>
internal sealed class User
{
    public const int EmailMaxLength = 256;
    public const int DisplayNameMaxLength = 200;
    public const int LocaleMaxLength = 16;

    private User(UserId id, string email, string normalizedEmail, string displayName, string locale, DateTimeOffset createdAt)
    {
        Id = id;
        Email = email;
        NormalizedEmail = normalizedEmail;
        DisplayName = displayName;
        Locale = locale;
        Status = UserStatus.Active;
        CreatedAt = createdAt;
    }

    public UserId Id { get; private set; }

    public string Email { get; private set; }

    /// <summary>Upper-cased, trimmed e-mail; unique. Lookups use it, never <see cref="Email"/>.</summary>
    public string NormalizedEmail { get; private set; }

    public string DisplayName { get; private set; }

    public string Locale { get; private set; }

    public UserStatus Status { get; private set; }

    /// <summary>ASP.NET Core Identity password hash (PBKDF2); <see langword="null"/> until a password is set.</summary>
    public string? PasswordHash { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutEndsAt { get; private set; }

    /// <summary>Role PA (security-and-authorization.md §3): platform permissions, no tenant by default.</summary>
    public bool IsPlatformAdmin { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    public bool IsActive => Status == UserStatus.Active;

    public static User Create(string email, string displayName, string locale, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);

        var trimmed = email.Trim();
        if (trimmed.Length > EmailMaxLength || !trimmed.Contains('@', StringComparison.Ordinal))
        {
            throw new ArgumentException("A valid e-mail address is required.", nameof(email));
        }

        var now = clock.UtcNow;
        return new User(UserId.New(now), trimmed, NormalizeEmail(trimmed), displayName.Trim(), locale.Trim(), now);
    }

    public static string NormalizeEmail(string email) =>
        (email ?? throw new ArgumentNullException(nameof(email))).Trim().ToUpperInvariant();

    public void SetPasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
    }

    public bool IsLockedOut(DateTimeOffset now) => LockoutEndsAt > now;

    /// <summary>Counts a wrong password; the <see cref="LockoutPolicy.MaxFailedAttempts"/>th locks the user out.</summary>
    public void RecordFailedLogin(DateTimeOffset now)
    {
        FailedLoginCount++;
        if (FailedLoginCount >= LockoutPolicy.MaxFailedAttempts)
        {
            LockoutEndsAt = now + LockoutPolicy.Duration;
            FailedLoginCount = 0;
        }
    }

    /// <summary>A new password was set (reset link): earlier failures and a running lockout no longer count.</summary>
    public void ClearLockout()
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
    }

    public void RecordSuccessfulLogin(DateTimeOffset now)
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
        LastLoginAt = now;
    }
}
