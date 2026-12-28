using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Platform.Domain.Properties;
using HospitalityOS.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Platform.Infrastructure;

/// <summary>Platform module persistence, schema <c>platform</c> (docs/03-modules/platform.md §7).</summary>
internal sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "platform";

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<Property> Properties => Set<Property>();

    public DbSet<Domain.FeatureFlags.FeatureFlag> FeatureFlags => Set<Domain.FeatureFlags.FeatureFlag>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlatformDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<Tenant>().HasQueryFilter(tenant => tenant.Id == CurrentTenantId);
        modelBuilder.Entity<Property>().HasQueryFilter(property => property.TenantId == CurrentTenantId);
        modelBuilder.Entity<Domain.FeatureFlags.FeatureFlag>().HasQueryFilter(flag => flag.TenantId == CurrentTenantId);
    }
}
