using HospitalityOS.Modules.Platform.Domain.FeatureFlags;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Platform.Infrastructure.Configurations;

internal sealed class FeatureFlagConfiguration : IEntityTypeConfiguration<FeatureFlag>
{
    public void Configure(EntityTypeBuilder<FeatureFlag> builder)
    {
        builder.ToTable("feature_flags");
        builder.HasKey(flag => flag.Id);
        builder.Property(flag => flag.Scope).HasConversion<string>().HasMaxLength(16);
        builder.Property(flag => flag.Key).HasMaxLength(64);

        // One value per flag and scope (multi-tenancy.md §6: the index starts with tenant_id).
        builder.HasIndex(flag => new { flag.TenantId, flag.Scope, flag.ScopeId, flag.Key }).IsUnique();
    }
}
