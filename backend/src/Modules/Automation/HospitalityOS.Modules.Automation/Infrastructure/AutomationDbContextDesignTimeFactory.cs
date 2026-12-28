using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HospitalityOS.Modules.Automation.Infrastructure;

/// <summary>Used only by <c>dotnet ef migrations add</c>; the placeholder connection string is never opened.</summary>
internal sealed class AutomationDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AutomationDbContext>
{
    public AutomationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AutomationDbContext>();
        ModuleDbContextOptions.Configure(options, "Host=localhost;Database=design_time", AutomationDbContext.Schema);
        return new AutomationDbContext(options.Options, new TenantContext());
    }
}
