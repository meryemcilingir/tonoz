using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Dining.Domain;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Infrastructure;

/// <summary>Dining module persistence, schema <c>dining</c> (docs/03-modules/dining.md): every table tenant-scoped, forced RLS.</summary>
internal sealed class DiningDbContext(DbContextOptions<DiningDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "dining";

    public DbSet<Outlet> Outlets => Set<Outlet>();

    public DbSet<MenuSection> Sections => Set<MenuSection>();

    public DbSet<MenuItem> Items => Set<MenuItem>();

    public DbSet<StockItem> Stock => Set<StockItem>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderLine> Lines => Set<OrderLine>();

    public DbSet<KitchenTicket> Tickets => Set<KitchenTicket>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DiningDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<Outlet>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<MenuSection>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<MenuItem>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<StockItem>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<Order>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<OrderLine>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<KitchenTicket>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
    }
}
