using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HospitalityOS.Modules.Notifications.Infrastructure;

/// <summary>Notifications module persistence, schema <c>notifications</c> (docs/03-modules/notifications.md §7).</summary>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<OpenItem> OpenItems => Set<OpenItem>();

    public DbSet<Handover> Handovers => Set<Handover>();

    public DbSet<HandoverItem> HandoverItems => Set<HandoverItem>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<Notification>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<OpenItem>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<Handover>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<HandoverItem>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
    }

    private sealed class UserIdConverter() : ValueConverter<UserId, Guid>(id => id.Value, value => new UserId(value));
}
