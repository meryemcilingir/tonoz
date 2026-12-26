using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HospitalityOS.Modules.Concierge.Infrastructure;

/// <summary>Used only by <c>dotnet ef migrations add</c>; the placeholder connection string is never opened.</summary>
internal sealed class ConciergeDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ConciergeDbContext>
{
    public ConciergeDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ConciergeDbContext>();
        ModuleDbContextOptions.Configure(options, "Host=localhost;Database=design_time", ConciergeDbContext.Schema);
        return new ConciergeDbContext(options.Options, new TenantContext());
    }
}
