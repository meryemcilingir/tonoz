using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Concierge.Domain;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Concierge.Infrastructure;

/// <summary>Concierge module persistence, schema <c>concierge</c> (docs/03-modules/concierge.md): every table tenant-scoped, forced RLS.</summary>
internal sealed class ConciergeDbContext(DbContextOptions<ConciergeDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "concierge";

    public DbSet<TranslationJob> Jobs => Set<TranslationJob>();

    public DbSet<TranslationCacheEntry> Cache => Set<TranslationCacheEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ConciergeDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<TranslationJob>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<TranslationCacheEntry>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
    }
}
