using HospitalityOS.BuildingBlocks.Food;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Guests.Contracts;
using HospitalityOS.Modules.Guests.Domain;
using HospitalityOS.Modules.Guests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Guests.Api;

/// <summary><see cref="IGuestsApi"/> in the caller's unit of work (ADR-0025: the booking links its booker atomically).</summary>
internal sealed class GuestsApi(GuestsDbContext db, ITenantContext tenant, IClock clock) : IGuestsApi
{
    public async Task<Guid> LinkBookerAsync(BookerDetails booker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(booker);
        var tenantId = tenant.RequireTenantId();
        var now = clock.UtcNow;
        var email = GuestProfile.NormalizeEmail(booker.Email);
        var lastName = GuestProfile.NormalizeName(booker.LastName);

        // Same e-mail AND same last name: the same guest. Same e-mail only: a new profile, flagged (agents, assistants and
        // OTA relay addresses book many different guests with one e-mail; owner, 2026-12-24). No e-mail: a new profile.
        GuestProfile? profile = null;
        Guid? possibleDuplicateOf = null;
        if (email is not null)
        {
            var sameEmail = await db.Profiles
                .Where(candidate => candidate.NormalizedEmail == email && candidate.ErasedAt == null)
                .OrderBy(candidate => candidate.CreatedAt)
                .ToListAsync(cancellationToken);
            profile = sameEmail.FirstOrDefault(candidate => candidate.NormalizedLastName == lastName && lastName.Length > 0);
            possibleDuplicateOf = profile is null ? sameEmail.FirstOrDefault()?.Id : null;
        }

        if (profile is null)
        {
            profile = GuestProfile.Create(tenantId, booker.FirstName, booker.LastName, booker.Email, booker.Phone, booker.Language, booker.VipLevel, possibleDuplicateOf, now);
            db.Profiles.Add(profile);
        }
        else
        {
            profile.Refresh(booker.Phone, booker.Language, booker.VipLevel, now);
        }

        db.Reservations.Add(GuestReservation.Link(tenantId, booker.ReservationId, profile.Id, booker.PropertyId, now));
        await db.SaveChangesAsync(cancellationToken);
        return profile.Id;
    }

    public async Task<bool> AllowsAiProcessingAsync(Guid stayId, CancellationToken cancellationToken)
    {
        var guestId = await db.History.AsNoTracking().Where(entry => entry.StayId == stayId).Select(entry => (Guid?)entry.GuestId).FirstOrDefaultAsync(cancellationToken);
        if (guestId is null)
        {
            return false;
        }

        var latest = await db.Consents.AsNoTracking()
            .Where(consent => consent.GuestId == guestId && consent.Type == ConsentType.AiProcessing)
            .OrderByDescending(consent => consent.Sequence)
            .FirstOrDefaultAsync(cancellationToken);
        return latest is { Granted: true };
    }

    public async Task<GuestRedactionTerms> GetRedactionTermsAsync(Guid stayId, CancellationToken cancellationToken)
    {
        var guestId = await db.History.AsNoTracking().Where(entry => entry.StayId == stayId).Select(entry => (Guid?)entry.GuestId).FirstOrDefaultAsync(cancellationToken);
        var profile = guestId is null ? null : await db.Profiles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == guestId && candidate.ErasedAt == null, cancellationToken);
        if (profile is null)
        {
            return GuestRedactionTerms.None;
        }

        // Each name part on its own ("Anna-Lena" as typed and both halves), at least two letters; the longest first.
        var terms = new[] { profile.FirstName, profile.LastName }
            .SelectMany(name => name.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Append(name))
            .Concat(new[] { profile.Email, profile.Phone }.OfType<string>())
            .Select(term => term.Trim())
            .Where(term => term.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(term => term.Length)
            .ToList();
        return new GuestRedactionTerms(terms);
    }

    public async Task<FoodNeeds> GetFoodNeedsAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        // The booking links its booker in the same transaction (ADR-0025): known at once, no event to wait for.
        var guestId = await db.Reservations.AsNoTracking().Where(link => link.ReservationId == reservationId).Select(link => (Guid?)link.GuestId).FirstOrDefaultAsync(cancellationToken);
        if (guestId is null || await db.Profiles.AsNoTracking().AnyAsync(profile => profile.Id == guestId && profile.ErasedAt != null, cancellationToken))
        {
            return FoodNeeds.None;
        }

        var rows = await db.Preferences.AsNoTracking()
            .Where(preference => preference.GuestId == guestId
                && ((preference.Category == PreferenceCategory.Allergy && preference.AllergyTag == AllergyTag.Food) || preference.Category == PreferenceCategory.Dietary))
            .OrderBy(preference => preference.RecordedAt)
            .ToListAsync(cancellationToken);
        var allergies = rows.Where(row => row.Category == PreferenceCategory.Allergy)
            .Select(row => new FoodAllergy(row.Allergen, row.Value, row.Allergen is null ? EuAllergens.FromName(row.Value) : null))
            .ToList();
        var dietary = rows.Where(row => row.Category == PreferenceCategory.Dietary).Select(row => row.Value).ToList();
        return new FoodNeeds(allergies, dietary);
    }
}
