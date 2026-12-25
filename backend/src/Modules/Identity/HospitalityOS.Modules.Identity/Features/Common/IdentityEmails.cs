using System.Net;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Domain.Invitations;
using HospitalityOS.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Identity.Features.Common;

/// <summary>
/// The Identity e-mails of task 3.8 (EN, TR). They carry a secret link and go only to the mail queue, after the unit of
/// work committed (ADR-0024); nothing here is logged.
/// </summary>
internal static class IdentityEmails
{
    public const string InvitationKind = "identity.invitation";

    public const string PasswordResetKind = "identity.password-reset";

    public static string KeyOf(byte[] hash) => Convert.ToHexString(hash);

    public static OutgoingEmail Invitation(Invitation invitation, string product, string hotel, string role, string link)
    {
        ArgumentNullException.ThrowIfNull(invitation);
        var tr = invitation.Language == "tr";
        var subject = tr ? $"{hotel}: {product} daveti" : $"{hotel}: your {product} invitation";
        var lines = tr
            ? new[]
            {
                "Merhaba,",
                $"{hotel} sizi {product} uygulamasına {role} olarak davet etti.",
                "Daveti kabul etmek için bağlantıyı açın (7 gün geçerlidir, yalnızca bir kez kullanılabilir):",
            }
            : new[]
            {
                "Hello,",
                $"{hotel} has invited you to {product} as {role}.",
                "Open the link to accept the invitation (valid for 7 days, works once):",
            };
        var closing = tr ? "Bu daveti beklemiyorsanız e-postayı yok sayabilirsiniz." : "If you did not expect this invitation, you can ignore this e-mail.";
        return Build(InvitationKind, KeyOf(invitation.TokenHash), invitation.TenantId.Value, invitation.Email, subject, lines, link, tr ? "Daveti kabul et" : "Accept invitation", closing);
    }

    public static OutgoingEmail PasswordReset(byte[] tokenHash, string email, string locale, string product, string link)
    {
        var tr = locale.StartsWith("tr", StringComparison.OrdinalIgnoreCase);
        var subject = tr ? $"{product} şifrenizi sıfırlayın" : $"Reset your {product} password";
        var lines = tr
            ? new[] { "Merhaba,", "Şifrenizi sıfırlamak için bağlantıyı açın (1 saat geçerlidir, yalnızca bir kez kullanılabilir):" }
            : new[] { "Hello,", "Open the link to choose a new password (valid for 1 hour, works once):" };
        var closing = tr
            ? "Şifre sıfırlama istemediyseniz bu e-postayı yok sayın; şifreniz değişmez."
            : "If you did not ask to reset your password, ignore this e-mail; your password stays the same.";
        return Build(PasswordResetKind, KeyOf(tokenHash), null, email, subject, lines, link, tr ? "Yeni şifre belirle" : "Choose a new password", closing);
    }

    private static OutgoingEmail Build(string kind, string key, Guid? tenantId, string to, string subject, string[] lines, string link, string action, string closing)
    {
        var text = string.Join("\n\n", lines) + $"\n\n{link}\n\n{closing}\n";
        var html = "<!doctype html><html><body style=\"font-family:sans-serif;line-height:1.5\">"
            + string.Concat(lines.Select(line => $"<p>{WebUtility.HtmlEncode(line)}</p>"))
            + $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">{WebUtility.HtmlEncode(action)}</a></p>"
            + $"<p style=\"color:#555\">{WebUtility.HtmlEncode(closing)}</p></body></html>";
        return new OutgoingEmail(kind, key, tenantId, to, subject, text, html);
    }
}

/// <summary>Records the invitation e-mail's delivery state on the invitation with that token hash (in its tenant).</summary>
internal sealed class InvitationEmailStatusSink : IEmailDeliveryStatusSink
{
    public string Kind => IdentityEmails.InvitationKind;

    public async Task RecordAsync(IServiceProvider services, string deliveryKey, Guid? tenantId, EmailDeliveryStatus status, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (tenantId is not { } tenant)
        {
            return;
        }

        services.GetRequiredService<TenantContext>().Set(new TenantId(tenant), null);
        var mapped = status switch
        {
            EmailDeliveryStatus.Sent => InvitationEmailStatus.Sent,
            EmailDeliveryStatus.Failed => InvitationEmailStatus.Failed,
            _ => InvitationEmailStatus.Queued,
        };
        await services.GetRequiredService<IDispatcher>().SendAsync(new RecordInvitationEmailStatus(Convert.FromHexString(deliveryKey), mapped), cancellationToken);
    }
}

/// <summary>The mail queue's outcome for one invitation e-mail (no endpoint; called by <see cref="InvitationEmailStatusSink"/>).</summary>
internal sealed record RecordInvitationEmailStatus(byte[] TokenHash, InvitationEmailStatus Status) : ICommand<Result>;

internal sealed class RecordInvitationEmailStatusHandler(IdentityDbContext db, IClock clock) : ICommandHandler<RecordInvitationEmailStatus, Result>
{
    public async Task<Result> HandleAsync(RecordInvitationEmailStatus request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invitation = await db.Invitations.SingleOrDefaultAsync(candidate => candidate.TokenHash == request.TokenHash, cancellationToken);
        if (invitation is not null)
        {
            invitation.RecordEmail(request.Status, clock.UtcNow);
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}
