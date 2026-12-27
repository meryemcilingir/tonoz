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

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations");
        builder.HasKey(conversation => conversation.Id);
        builder.Property(conversation => conversation.Id).ValueGeneratedNever();
        builder.Property(conversation => conversation.Language).HasMaxLength(8);
        builder.Property(conversation => conversation.RoomNumber).HasMaxLength(16);
        builder.HasIndex(conversation => new { conversation.TenantId, conversation.StayId }).IsUnique();
        builder.HasIndex(conversation => new { conversation.PropertyId, conversation.LastMessageAt });
        builder.HasIndex(conversation => new { conversation.TenantId, conversation.ReservationId });
    }
}

internal sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("messages");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.Role).HasConversion<string>().HasMaxLength(16);
        builder.Property(message => message.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(message => message.Text).HasMaxLength(ChatMessage.TextMaxLength);
        builder.Property(message => message.RedactedText).HasMaxLength(ChatMessage.TextMaxLength);
        builder.Property(message => message.Language).HasMaxLength(8);
        builder.Property(message => message.Provider).HasMaxLength(32);
        builder.Property(message => message.ProviderMilliseconds).HasColumnName("provider_ms");
        builder.HasIndex(message => new { message.ConversationId, message.CreatedAt });
        builder.HasIndex(message => new { message.PropertyId, message.CreatedAt });
    }
}

internal sealed class ToolInvocationConfiguration : IEntityTypeConfiguration<ToolInvocation>
{
    public void Configure(EntityTypeBuilder<ToolInvocation> builder)
    {
        builder.ToTable("tool_invocations");
        builder.HasKey(invocation => invocation.Id);
        builder.Property(invocation => invocation.Id).ValueGeneratedNever();
        builder.Property(invocation => invocation.Tool).HasMaxLength(64);
        builder.Property(invocation => invocation.Status).HasConversion<string>().HasMaxLength(24);
        builder.Property(invocation => invocation.Arguments).HasColumnType("jsonb");
        builder.Property(invocation => invocation.Details).HasColumnType("jsonb");
        builder.Property(invocation => invocation.Result).HasColumnType("jsonb");
        builder.Property(invocation => invocation.FailureCode).HasMaxLength(64);
        builder.Property(invocation => invocation.RowVersion).IsRowVersion();
        builder.Ignore(invocation => invocation.IdempotencyKey);
        builder.HasIndex(invocation => new { invocation.ConversationId, invocation.CreatedAt });
        builder.HasIndex(invocation => new { invocation.PropertyId, invocation.Status, invocation.CreatedAt });
        builder.HasIndex(invocation => new { invocation.StayId, invocation.CreatedAt });
    }
}

internal sealed class KnowledgeEntryConfiguration : IEntityTypeConfiguration<KnowledgeEntry>
{
    public void Configure(EntityTypeBuilder<KnowledgeEntry> builder)
    {
        builder.ToTable("knowledge_entries");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Language).HasMaxLength(8);
        builder.Property(entry => entry.Title).HasMaxLength(KnowledgeEntry.TitleMaxLength);
        builder.Property(entry => entry.Body).HasMaxLength(KnowledgeEntry.BodyMaxLength);
        builder.Property(entry => entry.RowVersion).IsRowVersion();
        builder.HasIndex(entry => new { entry.PropertyId, entry.Language, entry.IsActive });
    }
}

internal sealed class ConciergeSettingsConfiguration : IEntityTypeConfiguration<ConciergeSettings>
{
    public void Configure(EntityTypeBuilder<ConciergeSettings> builder)
    {
        builder.ToTable("settings");
        builder.HasKey(settings => settings.PropertyId);
        builder.Property(settings => settings.DisabledTools).HasColumnType("text[]");
        builder.Property(settings => settings.ChatOrderDailyLimit).HasPrecision(19, 4);
        builder.Property(settings => settings.EmergencyNumber).HasMaxLength(32);
        builder.Property(settings => settings.RowVersion).IsRowVersion();
    }
}

internal sealed class TokenUsageConfiguration : IEntityTypeConfiguration<TokenUsage>
{
    public void Configure(EntityTypeBuilder<TokenUsage> builder)
    {
        builder.ToTable("token_usage");
        builder.HasKey(usage => usage.Id);
        builder.Property(usage => usage.Id).ValueGeneratedNever();
        builder.Property(usage => usage.Provider).HasMaxLength(32);
        builder.HasIndex(usage => new { usage.TenantId, usage.PropertyId, usage.Day, usage.Provider }).IsUnique();
        builder.HasIndex(usage => new { usage.TenantId, usage.Day });
    }
}
