using HospitalityOS.Modules.Guests.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Guests.Infrastructure.Configurations;

internal sealed class GuestProfileConfiguration : IEntityTypeConfiguration<GuestProfile>
{
    public void Configure(EntityTypeBuilder<GuestProfile> builder)
    {
        builder.ToTable("profiles");
        builder.HasKey(profile => profile.Id);
        builder.Property(profile => profile.Id).ValueGeneratedNever();
        builder.Property(profile => profile.FirstName).HasMaxLength(GuestProfile.NameMaxLength);
        builder.Property(profile => profile.LastName).HasMaxLength(GuestProfile.NameMaxLength);
        builder.Property(profile => profile.NormalizedLastName).HasMaxLength(GuestProfile.NameMaxLength * 2);
        builder.Property(profile => profile.Email).HasMaxLength(GuestProfile.EmailMaxLength);
        builder.Property(profile => profile.NormalizedEmail).HasMaxLength(GuestProfile.EmailMaxLength);
        builder.Property(profile => profile.Phone).HasMaxLength(GuestProfile.PhoneMaxLength);
        builder.Property(profile => profile.Language).HasMaxLength(GuestProfile.LanguageMaxLength);
        builder.HasIndex(profile => new { profile.TenantId, profile.NormalizedEmail, profile.NormalizedLastName });
        builder.HasIndex(profile => new { profile.TenantId, profile.NormalizedLastName });
    }
}

internal sealed class GuestReservationConfiguration : IEntityTypeConfiguration<GuestReservation>
{
    public void Configure(EntityTypeBuilder<GuestReservation> builder)
    {
        builder.ToTable("reservations");
        builder.HasKey(link => new { link.TenantId, link.ReservationId });
        builder.HasOne<GuestProfile>().WithMany().HasForeignKey(link => link.GuestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(link => new { link.TenantId, link.GuestId });
    }
}

internal sealed class StayHistoryEntryConfiguration : IEntityTypeConfiguration<StayHistoryEntry>
{
    public void Configure(EntityTypeBuilder<StayHistoryEntry> builder)
    {
        builder.ToTable("stay_history");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Kind).HasConversion<string>().HasMaxLength(32);
        builder.HasOne<GuestProfile>().WithMany().HasForeignKey(entry => entry.GuestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(entry => new { entry.TenantId, entry.GuestId, entry.OccurredAt });
        builder.HasIndex(entry => new { entry.TenantId, entry.StayId });
    }
}

internal sealed class GuestPreferenceConfiguration : IEntityTypeConfiguration<GuestPreference>
{
    public void Configure(EntityTypeBuilder<GuestPreference> builder)
    {
        builder.ToTable("preferences", table => table.HasCheckConstraint("ck_preferences_allergy_tagged", "category <> 'Allergy' OR allergy_tag IS NOT NULL"));
        builder.HasKey(preference => preference.Id);
        builder.Property(preference => preference.Id).ValueGeneratedNever();
        builder.Property(preference => preference.Category).HasConversion<string>().HasMaxLength(32);
        builder.Property(preference => preference.AllergyTag).HasConversion<string>().HasMaxLength(16);
        builder.Property(preference => preference.Allergen).HasMaxLength(16);
        builder.Property(preference => preference.Department).HasConversion<string>().HasMaxLength(32);
        builder.Property(preference => preference.Source).HasConversion<string>().HasMaxLength(16);
        builder.Property(preference => preference.Value).HasMaxLength(GuestPreference.ValueMaxLength);
        builder.HasOne<GuestProfile>().WithMany().HasForeignKey(preference => preference.GuestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(preference => new { preference.TenantId, preference.GuestId });
    }
}

internal sealed class GuestConsentConfiguration : IEntityTypeConfiguration<GuestConsent>
{
    public void Configure(EntityTypeBuilder<GuestConsent> builder)
    {
        builder.ToTable("consents");
        builder.HasKey(consent => consent.Id);
        builder.Property(consent => consent.Id).ValueGeneratedNever();
        builder.Property(consent => consent.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(consent => consent.Source).HasConversion<string>().HasMaxLength(16);
        builder.HasOne<GuestProfile>().WithMany().HasForeignKey(consent => consent.GuestId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(consent => consent.Sequence).UseIdentityAlwaysColumn();
        builder.HasIndex(consent => consent.Sequence).IsUnique();
        builder.HasIndex(consent => new { consent.TenantId, consent.GuestId, consent.Type, consent.Sequence });
    }
}
