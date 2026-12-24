using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Identity.Domain.Invitations;
using HospitalityOS.Modules.Identity.Domain.Memberships;
using HospitalityOS.Modules.Identity.Domain.Roles;
using HospitalityOS.Modules.Identity.Domain.Sessions;
using HospitalityOS.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Identity.Infrastructure;

/// <summary>
/// Identity module persistence, schema <c>identity</c> (docs/03-modules/identity.md §7). Users, sessions, refresh and
/// password reset tokens are global (no tenant, no RLS, ADR-0013); memberships and role assignments are tenant-scoped.
/// </summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenantContext, DbSession session)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "identity";

    public DbSet<User> Users => Set<User>();

    public DbSet<Membership> Memberships => Set<Membership>();

    public DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();

    public DbSet<UserSession> Sessions => Set<UserSession>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    /// <summary>The verified user of a tenant-less unit of work (<see cref="DbSession.ActAsUserAsync"/>), else null.</summary>
    private UserId? ActingUserId => session.ActingUserId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);

        // T1 in the application layer, mirroring the two RLS policies (T2): rows of the current tenant, or — in a
        // tenant-less unit of work after the user was verified — that user's own rows in any tenant.
        modelBuilder.Entity<Membership>().HasQueryFilter(
            membership => membership.TenantId == CurrentTenantId || membership.UserId == ActingUserId);
        modelBuilder.Entity<RoleAssignment>().HasQueryFilter(
            assignment => assignment.TenantId == CurrentTenantId || assignment.UserId == ActingUserId);
        modelBuilder.Entity<Invitation>().HasQueryFilter(invitation => invitation.TenantId == CurrentTenantId);
    }
}
