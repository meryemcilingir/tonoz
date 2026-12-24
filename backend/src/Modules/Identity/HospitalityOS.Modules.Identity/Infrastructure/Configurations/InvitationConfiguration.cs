using HospitalityOS.Modules.Identity.Domain.Invitations;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Identity.Infrastructure.Configurations;

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("invitations");
        builder.HasKey(invitation => invitation.Id);
        builder.Property(invitation => invitation.Id).ValueGeneratedNever();
        builder.Property(invitation => invitation.Email).HasMaxLength(User.EmailMaxLength);
        builder.Property(invitation => invitation.NormalizedEmail).HasMaxLength(User.EmailMaxLength);
        builder.Property(invitation => invitation.RoleCode).HasMaxLength(RoleAssignment.RoleCodeMaxLength);
        builder.Property(invitation => invitation.ScopeType).HasConversion<string>().HasMaxLength(32);
        builder.Property(invitation => invitation.Language).HasMaxLength(Invitation.LanguageMaxLength);
        builder.Property(invitation => invitation.TokenHash).HasMaxLength(32);
        builder.Property(invitation => invitation.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(invitation => invitation.EmailStatus).HasConversion<string>().HasMaxLength(32);
        builder.Ignore(invitation => invitation.ScopePropertyId);

        // Global: a link is located before any tenant is known (ADR-0024, TenantLocator as in ADR-0022).
        builder.HasIndex(invitation => invitation.TokenHash).IsUnique();
        builder.HasIndex(invitation => new { invitation.TenantId, invitation.NormalizedEmail, invitation.Status });
    }
}

internal sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.ToTable("password_reset_tokens");
        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).ValueGeneratedNever();
        builder.Property(token => token.TokenHash).HasMaxLength(32);
        builder.HasOne<User>().WithMany().HasForeignKey(token => token.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(token => token.TokenHash).IsUnique();
        builder.HasIndex(token => new { token.UserId, token.CreatedAt });
    }
}
