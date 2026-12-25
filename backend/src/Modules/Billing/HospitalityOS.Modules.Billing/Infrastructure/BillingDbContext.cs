using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Billing.Infrastructure;

/// <summary>Billing module persistence, schema <c>billing</c> (docs/03-modules/billing.md §7).</summary>
internal sealed class BillingDbContext(DbContextOptions<BillingDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "billing";

    public DbSet<Folio> Folios => Set<Folio>();

    public DbSet<FolioEntry> Entries => Set<FolioEntry>();

    public DbSet<BillingBusinessDate> BusinessDates => Set<BillingBusinessDate>();

    public DbSet<LateCharge> LateCharges => Set<LateCharge>();

    public DbSet<LateChargeResolution> LateChargeResolutions => Set<LateChargeResolution>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BillingDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<Folio>().HasQueryFilter(folio => folio.TenantId == CurrentTenantId);
        modelBuilder.Entity<FolioEntry>().HasQueryFilter(entry => entry.TenantId == CurrentTenantId);
        modelBuilder.Entity<BillingBusinessDate>().HasQueryFilter(copy => copy.TenantId == CurrentTenantId);
        modelBuilder.Entity<LateCharge>().HasQueryFilter(charge => charge.TenantId == CurrentTenantId);
        modelBuilder.Entity<LateChargeResolution>().HasQueryFilter(resolution => resolution.TenantId == CurrentTenantId);
        modelBuilder.Entity<BillingBusinessDate>(builder =>
        {
            builder.ToTable("business_dates");
            builder.HasKey(copy => copy.PropertyId);
            builder.Property(copy => copy.PropertyId).ValueGeneratedNever();
            builder.HasIndex(copy => new { copy.TenantId, copy.PropertyId }).IsUnique();
        });
    }
}
