using FluentValidation;
using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Domain.Users;
using HospitalityOS.Modules.Identity.Features.Common;
using HospitalityOS.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Identity.Features.PasswordReset;

internal static class PasswordResetErrors
{
    public static readonly Error LinkInvalid = Error.BusinessRule(
        "identity.reset_link_invalid",
        "This password reset link is not valid any more. Ask for a new one on the sign-in page.");
}

/// <summary>
/// Forgot password (task 3.8): a reset link for an active account with a password. Tenant-less (users are global,
/// ADR-0013/ADR-0024). The answer never says whether the e-mail has an account — the endpoint answers 202 either way and
/// the e-mail (if any) leaves through the mail queue in the background. A new link invalidates earlier unused ones;
/// more than <see cref="PasswordResetToken.MaxPerHour"/> per hour are not sent.
/// </summary>
internal sealed record RequestPasswordReset(string Email) : ICommand<Result<PasswordResetOutcome>>, ITenantlessRequest
{
    public override string ToString() => "RequestPasswordReset { Email = *** }";
}

/// <summary>The e-mail to queue after the commit, or none (unknown, inactive or limited account: the same 202).</summary>
internal sealed record PasswordResetOutcome(OutgoingEmail? Email)
{
    public static readonly PasswordResetOutcome Nothing = new((OutgoingEmail?)null);
}

internal sealed class RequestPasswordResetValidator : AbstractValidator<RequestPasswordReset>
{
    public RequestPasswordResetValidator() => RuleFor(request => request.Email).NotEmpty().MaximumLength(User.EmailMaxLength);
}

internal sealed class RequestPasswordResetHandler(IdentityDbContext db, StaffLinks links, Microsoft.Extensions.Options.IOptions<EmailOptions> email, ISecurityEventLog securityEvents, IClock clock)
    : ICommandHandler<RequestPasswordReset, Result<PasswordResetOutcome>>
{
    public async Task<Result<PasswordResetOutcome>> HandleAsync(RequestPasswordReset request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;
        var normalized = User.NormalizeEmail(request.Email);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.NormalizedEmail == normalized, cancellationToken);
        if (user is not { IsActive: true, PasswordHash: not null })
        {
            await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.PasswordResetRequested, user?.Id.Value, Outcome: user is null ? "unknown_account" : "inactive"), cancellationToken);
            return PasswordResetOutcome.Nothing;
        }

        var since = now - TimeSpan.FromHours(1);
        var earlier = await db.PasswordResetTokens.Where(token => token.UserId == user.Id && (token.CreatedAt > since || (token.UsedAt == null && token.InvalidatedAt == null))).ToListAsync(cancellationToken);
        if (earlier.Count(token => token.CreatedAt > since) >= PasswordResetToken.MaxPerHour)
        {
            await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.PasswordResetRequested, user.Id.Value, Outcome: "limited"), cancellationToken);
            return PasswordResetOutcome.Nothing;
        }

        foreach (var token in earlier)
        {
            token.Invalidate(now);
        }

        var (issued, secret) = PasswordResetToken.Issue(user.Id, now);
        db.PasswordResetTokens.Add(issued);
        await db.SaveChangesAsync(cancellationToken);
        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.PasswordResetRequested, user.Id.Value, Outcome: "sent"), cancellationToken);
        return new PasswordResetOutcome(IdentityEmails.PasswordReset(issued.TokenHash, user.Email, user.Locale, email.Value.ProductName, links.ForPasswordReset(secret)));
    }
}

/// <summary>
/// Sets a new password with a reset link: single use (a conditional update wins a race), the account's lockout is
/// cleared, every session ends and the other unused links of the account stop working. Tenant-less.
/// </summary>
internal sealed record ResetPassword(string Token, string NewPassword) : ICommand<Result>, ITenantlessRequest
{
    public override string ToString() => "ResetPassword { Token = ***, NewPassword = *** }";
}

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPassword>
{
    public ResetPasswordValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(GuestSecret.MaxLength);
        RuleFor(request => request.NewPassword).NotEmpty().MinimumLength(PasswordRules.MinLength).MaximumLength(PasswordRules.MaxLength);
    }
}

internal sealed class ResetPasswordHandler(IdentityDbContext db, IPasswordHasher<User> hasher, ISecurityEventLog securityEvents, IClock clock)
    : ICommandHandler<ResetPassword, Result>
{
    public async Task<Result> HandleAsync(ResetPassword request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;
        var hash = GuestSecret.Hash(request.Token);

        // Single use, also under a race: only one request flips used_at.
        var claimed = await db.PasswordResetTokens
            .Where(token => token.TokenHash == hash && token.UsedAt == null && token.InvalidatedAt == null && token.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.UsedAt, now), cancellationToken);
        var token = claimed == 1 ? await db.PasswordResetTokens.AsNoTracking().SingleAsync(candidate => candidate.TokenHash == hash, cancellationToken) : null;
        var user = token is null ? null : await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == token.UserId, cancellationToken);
        if (token is null || user is not { IsActive: true })
        {
            await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.PasswordResetCompleted, user?.Id.Value, Outcome: "invalid_link"), cancellationToken);
            return PasswordResetErrors.LinkInvalid;
        }

        user.SetPasswordHash(hasher.HashPassword(user, request.NewPassword));
        user.ClearLockout();
        var sessions = await db.Sessions.Where(session => session.UserId == user.Id && session.RevokedAt == null).ToListAsync(cancellationToken);
        foreach (var session in sessions)
        {
            session.Revoke("password_reset", now);
        }

        var others = await db.PasswordResetTokens.Where(candidate => candidate.UserId == user.Id && candidate.UsedAt == null && candidate.InvalidatedAt == null).ToListAsync(cancellationToken);
        foreach (var other in others)
        {
            other.Invalidate(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await securityEvents.RecordAsync(new SecurityEvent(SecurityEventKinds.PasswordResetCompleted, user.Id.Value, Outcome: "reset"), cancellationToken);
        return Result.Success();
    }
}

internal sealed record PasswordResetRequestBody(string Email);

internal sealed record PasswordResetBody(string Token, string NewPassword);

internal static class PasswordResetEndpoints
{
    private const string Exemption = "Forgot password (ADR-0024): anonymous by nature; the same answer for every e-mail, rate-limited per IP and per account";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var resets = endpoints.MapGroup("/api/password-resets").WithTags("Password resets");

        // 202 with no body for every e-mail (known, unknown, limited): the response must not tell them apart.
        resets.MapPost(
                string.Empty,
                async Task<Results<Accepted, ProblemHttpResult>> (PasswordResetRequestBody body, IDispatcher dispatcher, IMailOutbox queue, HttpContext http, CancellationToken cancellationToken) =>
                {
                    SessionHttp.NoStore(http);
                    var result = await dispatcher.SendAsync(new RequestPasswordReset(body.Email ?? string.Empty), cancellationToken);
                    if (result.IsFailure && result.Error.Type == ErrorType.Validation)
                    {
                        return result.Error.ToProblem();
                    }

                    if (result is { IsSuccess: true, Value.Email: { } email })
                    {
                        queue.TryEnqueue(email);
                    }

                    return TypedResults.Accepted((string?)null);
                })
            .WithName("RequestPasswordReset")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.PasswordResets)
            .AllowAnonymousWithoutPermission(Exemption);

        resets.MapPost(
                "/confirmations",
                async (PasswordResetBody body, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    SessionHttp.NoStore(http);
                    return (await dispatcher.SendAsync(new ResetPassword(body.Token ?? string.Empty, body.NewPassword ?? string.Empty), cancellationToken)).ToHttpResult();
                })
            .WithName("ResetPassword")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.PasswordResets)
            .AllowAnonymousWithoutPermission(Exemption);
    }
}
