using HospitalityOS.BuildingBlocks.Security;

namespace HospitalityOS.Modules.Identity.Domain.Users;

/// <summary>
/// A password reset link (task 3.8, ADR-0024). Global like the user it belongs to (no tenant, no RLS): the SHA-256 of 256
/// random bits, single use, valid for <see cref="Lifetime"/>. A newer link invalidates every earlier unused one (owner,
/// 2026-12-24); at most <see cref="MaxPerHour"/> links per user and hour are sent.
/// </summary>
internal sealed class PasswordResetToken
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    public const int MaxPerHour = 3;

    private PasswordResetToken()
    {
        TokenHash = [];
    }

    public Guid Id { get; private set; }

    public UserId UserId { get; private set; }

    public byte[] TokenHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    /// <summary>A newer link was requested, or the password was reset with another one.</summary>
    public DateTimeOffset? InvalidatedAt { get; private set; }

    public static (PasswordResetToken Token, string Secret) Issue(UserId userId, DateTimeOffset now)
    {
        var secret = GuestSecret.New(GuestSecret.AccessTokenBytes);
        return (new PasswordResetToken
        {
            Id = Guid.CreateVersion7(now),
            UserId = userId,
            TokenHash = GuestSecret.Hash(secret),
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        }, secret);
    }

    public bool IsUsable(DateTimeOffset now) => UsedAt is null && InvalidatedAt is null && now < ExpiresAt;

    public void Invalidate(DateTimeOffset now) => InvalidatedAt ??= now;
}
