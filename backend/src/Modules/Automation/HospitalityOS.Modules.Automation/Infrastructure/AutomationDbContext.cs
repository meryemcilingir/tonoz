using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Automation.Domain;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Automation.Infrastructure;

/// <summary>Automation module persistence, schema <c>automation</c> (docs/03-modules/automation.md): every table tenant-scoped, forced RLS.</summary>
internal sealed class AutomationDbContext(DbContextOptions<AutomationDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "automation";

    public DbSet<AutomationRule> Rules => Set<AutomationRule>();

    public DbSet<AutomationRuleVersion> RuleVersions => Set<AutomationRuleVersion>();

    public DbSet<AutomationExecution> Executions => Set<AutomationExecution>();

    public DbSet<AutomationSettings> Settings => Set<AutomationSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AutomationDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<AutomationRule>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<AutomationRuleVersion>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<AutomationExecution>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<AutomationSettings>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
    }
}
