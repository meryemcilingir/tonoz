using HospitalityOS.Modules.Concierge.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Concierge.Infrastructure.Configurations;

internal sealed class TranslationJobConfiguration : IEntityTypeConfiguration<TranslationJob>
{
    public void Configure(EntityTypeBuilder<TranslationJob> builder)
    {
        builder.ToTable("translation_jobs");
        builder.HasKey(job => job.Id);
        builder.Property(job => job.Id).ValueGeneratedNever();
        builder.Property(job => job.SourceType).HasMaxLength(32);
        builder.Property(job => job.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(job => job.Outcome).HasMaxLength(32);
        builder.HasIndex(job => new { job.TenantId, job.SourceType, job.SourceId }).IsUnique();
        builder.HasIndex(job => new { job.PropertyId, job.Status, job.CreatedAt });
    }
}

internal sealed class TranslationCacheEntryConfiguration : IEntityTypeConfiguration<TranslationCacheEntry>
{
    public void Configure(EntityTypeBuilder<TranslationCacheEntry> builder)
    {
        builder.ToTable("translation_cache");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.KeyHash).HasMaxLength(64);
        builder.Property(entry => entry.SourceLanguage).HasMaxLength(16);
        builder.Property(entry => entry.TargetLanguage).HasMaxLength(16);
        builder.Property(entry => entry.Text).HasMaxLength(4000);
        builder.Property(entry => entry.Provider).HasMaxLength(32);
        builder.HasIndex(entry => new { entry.TenantId, entry.PropertyId, entry.KeyHash }).IsUnique();
        builder.HasIndex(entry => new { entry.PropertyId, entry.CreatedAt });
    }
}
