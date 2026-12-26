using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Food;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Guests.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Guests.Domain;
using HospitalityOS.Modules.Guests.Infrastructure;
using HospitalityOS.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Guests.Features;

internal static class GuestErrors
{
    public static readonly Error NotFound = Error.NotFound("guests.guest_not_found", "The guest was not found.");

    public static readonly Error Erased = Error.Conflict("guests.guest_erased", "This guest's personal data has been erased.");

    public static readonly Error NoProfile = Error.NotFound("guests.no_profile", "There is no guest profile for this stay yet.");
}

// ---------- Views ----------

internal sealed record GuestSummary(Guid Id, string FirstName, string LastName, string Language, int VipLevel, bool PossibleDuplicate);

internal sealed record PreferenceView(Guid Id, string Category, string? AllergyTag, string? Department, string Value, string Source, DateTimeOffset RecordedAt, string? Allergen);

/// <summary>The latest decision per consent type; never decided = not given (opt-in), with no source.</summary>
internal sealed record ConsentView(string Type, bool Granted, string? Source, Guid? RecordedBy, DateTimeOffset? RecordedAt);

/// <summary>One consent decision as recorded, for the history (newest first, in the order of the database sequence).</summary>
internal sealed record ConsentDecisionView(string Type, bool Granted, string Source, Guid? RecordedBy, DateTimeOffset RecordedAt);

internal sealed record HistoryView(string Kind, Guid ReservationId, Guid? StayId, DateOnly? Date, DateOnly? Departure, DateTimeOffset OccurredAt);

/// <summary>
/// A guest as the caller's department may see them (matrix note 7, <see cref="GuestDataAudience"/>). Front office: all of
/// it. Housekeeping and F&amp;B: name, language, VIP level and their department's preferences — contact data, consents,
/// history and the duplicate hint are <see langword="null"/>, never sent.
/// </summary>
internal sealed record GuestView(
    Guid Id,
    string FirstName,
    string LastName,
    string Language,
    int VipLevel,
    bool Erased,
    IReadOnlyList<string> Departments,
    IReadOnlyList<PreferenceView> Preferences,
    string? Email,
    string? Phone,
    Guid? PossibleDuplicateOf,
    IReadOnlyList<ConsentView>? Consents,
    IReadOnlyList<HistoryView>? History,
    IReadOnlyList<ConsentDecisionView>? ConsentHistory);

internal sealed class GuestReader(GuestsDbContext db, IIdentityApi identity, ICurrentUser user)
{
    public async Task<IReadOnlySet<GuestDepartment>> DepartmentsAsync(CancellationToken cancellationToken) =>
        user.UserId is { } userId ? GuestDataAudience.DepartmentsOf(await identity.RoleCodesAsync(userId, cancellationToken)) : new HashSet<GuestDepartment>();

    public async Task<Result<GuestView>> ViewAsync(Guid guestId, CancellationToken cancellationToken)
    {
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == guestId, cancellationToken);
        if (profile is null)
        {
            return GuestErrors.NotFound;
        }

        var departments = await DepartmentsAsync(cancellationToken);
        var full = GuestDataAudience.SeesFullProfile(departments);
        var preferences = (await db.Preferences.AsNoTracking().Where(preference => preference.GuestId == guestId).OrderBy(preference => preference.RecordedAt).ToListAsync(cancellationToken))
            .Where(preference => GuestDataAudience.MaySee(departments, preference))
            .Select(preference => new PreferenceView(preference.Id, preference.Category.ToString(), preference.AllergyTag?.ToString(), preference.Department?.ToString(), preference.Value, preference.Source.ToString(), preference.RecordedAt, preference.Allergen))
            .ToList();

        IReadOnlyList<ConsentView>? consents = null;
        IReadOnlyList<HistoryView>? history = null;
        IReadOnlyList<ConsentDecisionView>? consentHistory = null;
        if (full)
        {
            var decisions = await db.Consents.AsNoTracking().Where(consent => consent.GuestId == guestId).OrderByDescending(consent => consent.Sequence).ToListAsync(cancellationToken);
            consents = Latest(decisions);
            consentHistory = [.. decisions.Select(decision => new ConsentDecisionView(decision.Type.ToString(), decision.Granted, decision.Source.ToString(), decision.RecordedBy?.Value, decision.RecordedAt))];
            history = await db.History.AsNoTracking().Where(entry => entry.GuestId == guestId).OrderByDescending(entry => entry.OccurredAt)
                .Select(entry => new HistoryView(entry.Kind.ToString(), entry.ReservationId, entry.StayId, entry.Date, entry.Departure, entry.OccurredAt))
                .ToListAsync(cancellationToken);
        }

        return new GuestView(
            profile.Id,
            profile.FirstName,
            profile.LastName,
            profile.Language,
            profile.VipLevel,
            profile.IsErased,
            [.. departments.Select(department => department.ToString()).Order(StringComparer.Ordinal)],
            preferences,
            full ? profile.Email : null,
            full ? profile.Phone : null,
            full ? profile.PossibleDuplicateOf : null,
            consents,
            history,
            consentHistory);
    }

    /// <summary>The latest decision per consent type (append-only rows); a type never decided is not given.</summary>
    public static async Task<IReadOnlyList<ConsentView>> LatestConsentsAsync(GuestsDbContext db, Guid guestId, CancellationToken cancellationToken)
    {
        var rows = await db.Consents.AsNoTracking().Where(consent => consent.GuestId == guestId).ToListAsync(cancellationToken);
        return Latest(rows);
    }

    /// <summary>Per type the decision with the highest sequence (rule GU4: the database order, never the timestamp).</summary>
    private static IReadOnlyList<ConsentView> Latest(IReadOnlyList<GuestConsent> rows) =>
        [.. Enum.GetValues<ConsentType>().Select(type =>
            rows.Where(row => row.Type == type).MaxBy(row => row.Sequence) is { } latest
                ? new ConsentView(type.ToString(), latest.Granted, latest.Source.ToString(), latest.RecordedBy?.Value, latest.RecordedAt)
                : new ConsentView(type.ToString(), false, null, null, null))];
}

// ---------- Queries ----------

/// <summary>Guests by name (front office: also by e-mail), newest first; at most 50.</summary>
internal sealed record SearchGuests(string? Search) : IQuery<Result<IReadOnlyList<GuestSummary>>>;

internal sealed class SearchGuestsHandler(GuestsDbContext db, GuestReader reader) : IQueryHandler<SearchGuests, Result<IReadOnlyList<GuestSummary>>>
{
    public async Task<Result<IReadOnlyList<GuestSummary>>> HandleAsync(SearchGuests request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var full = GuestDataAudience.SeesFullProfile(await reader.DepartmentsAsync(cancellationToken));
        var query = db.Profiles.AsNoTracking().Where(profile => profile.ErasedAt == null);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var name = GuestProfile.NormalizeName(request.Search);
            var email = GuestProfile.NormalizeEmail(request.Search);
            query = query.Where(profile =>
                (name.Length > 0 && profile.NormalizedLastName.StartsWith(name))
                || (full && email != null && profile.NormalizedEmail == email));
        }

        var found = await query.OrderByDescending(profile => profile.UpdatedAt).Take(50).ToListAsync(cancellationToken);
        return found.Select(profile => new GuestSummary(profile.Id, profile.FirstName, profile.LastName, profile.Language, profile.VipLevel, full && profile.PossibleDuplicateOf != null)).ToList();
    }
}

internal sealed record GetGuest(Guid Id) : IQuery<Result<GuestView>>;

internal sealed class GetGuestHandler(GuestReader reader) : IQueryHandler<GetGuest, Result<GuestView>>
{
    public Task<Result<GuestView>> HandleAsync(GetGuest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return reader.ViewAsync(request.Id, cancellationToken);
    }
}

/// <summary>The guest of a reservation (the booker linked at booking time, ADR-0025).</summary>
internal sealed record GetReservationGuest(Guid ReservationId) : IQuery<Result<GuestView>>;

internal sealed class GetReservationGuestHandler(GuestsDbContext db, GuestReader reader) : IQueryHandler<GetReservationGuest, Result<GuestView>>
{
    public async Task<Result<GuestView>> HandleAsync(GetReservationGuest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var link = await db.Reservations.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.ReservationId == request.ReservationId, cancellationToken);
        return link is null ? GuestErrors.NoProfile : await reader.ViewAsync(link.GuestId, cancellationToken);
    }
}

// ---------- Preferences (front office) ----------

internal sealed record AddPreference(Guid GuestId, string Category, string? AllergyTag, string? Department, string Value, string? Allergen = null) : ICommand<Result<PreferenceView>>;

/// <summary>
/// The body is checked in the handler, after the guest was found: another tenant's guest id answers 404 whatever the body
/// (tenant isolation suite), never a 400 that would confirm nothing about it but still answer differently.
/// </summary>
internal static class GuestInput
{
    public static Error? CheckPreference(AddPreference request)
    {
        var category = Enum.TryParse<PreferenceCategory>(request.Category, out var parsed) ? parsed : (PreferenceCategory?)null;
        string? message = category switch
        {
            null => "Unknown category.",
            _ when string.IsNullOrWhiteSpace(request.Value) || request.Value.Length > GuestPreference.ValueMaxLength => $"A value of 1 to {GuestPreference.ValueMaxLength} characters is required.",
            PreferenceCategory.Allergy when !Enum.TryParse<AllergyTag>(request.AllergyTag, out _) => "An allergy is tagged Food or Room.",
            PreferenceCategory.Allergy when request.Allergen is not null && (request.AllergyTag != nameof(AllergyTag.Food) || !EuAllergens.IsCodeOrOther(request.Allergen)) =>
                "A food allergy's allergen is one of the 14 EU allergens or Other.",
            PreferenceCategory.Note when !Enum.TryParse<GuestDepartment>(request.Department, out _) => "A note is for FrontOffice, Housekeeping or FoodAndBeverage.",
            _ => null,
        };
        return message is null ? null : Error.Validation("request.validation_failed", message);
    }

    public static Error? CheckConsentType(string? type) =>
        Enum.TryParse<ConsentType>(type, out _) ? null : Error.Validation("request.validation_failed", "Unknown consent type.");
}

internal sealed class AddPreferenceHandler(GuestsDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock) : ICommandHandler<AddPreference, Result<PreferenceView>>
{
    public async Task<Result<PreferenceView>> HandleAsync(AddPreference request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == request.GuestId, cancellationToken);
        if (profile is null)
        {
            return GuestErrors.NotFound;
        }

        if (profile.IsErased)
        {
            return GuestErrors.Erased;
        }

        if (GuestInput.CheckPreference(request) is { } invalid)
        {
            return invalid;
        }

        var preference = GuestPreference.Record(
            tenant.RequireTenantId(),
            profile.Id,
            Enum.Parse<PreferenceCategory>(request.Category),
            Enum.TryParse<AllergyTag>(request.AllergyTag, out var tag) ? tag : null,
            Enum.TryParse<GuestDepartment>(request.Department, out var department) ? department : null,
            request.Value,
            DataSource.Staff,
            user.UserId,
            clock.UtcNow,
            request.Allergen);
        db.Preferences.Add(preference);
        await db.SaveChangesAsync(cancellationToken);
        return new PreferenceView(preference.Id, preference.Category.ToString(), preference.AllergyTag?.ToString(), preference.Department?.ToString(), preference.Value, preference.Source.ToString(), preference.RecordedAt, preference.Allergen);
    }
}

internal sealed record RemovePreference(Guid GuestId, Guid PreferenceId) : ICommand<Result>;

internal sealed class RemovePreferenceHandler(GuestsDbContext db) : ICommandHandler<RemovePreference, Result>
{
    public async Task<Result> HandleAsync(RemovePreference request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var preference = await db.Preferences.SingleOrDefaultAsync(candidate => candidate.Id == request.PreferenceId && candidate.GuestId == request.GuestId, cancellationToken);
        if (preference is null)
        {
            return GuestErrors.NotFound;
        }

        db.Preferences.Remove(preference);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---------- Consents ----------

/// <summary>Reception records a consent decision the guest gave in person (Source Staff, who, when); the latest one wins.</summary>
internal sealed record RecordConsent(Guid GuestId, string Type, bool Granted) : ICommand<Result<IReadOnlyList<ConsentView>>>;

internal sealed class RecordConsentHandler(GuestsDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock) : ICommandHandler<RecordConsent, Result<IReadOnlyList<ConsentView>>>
{
    public async Task<Result<IReadOnlyList<ConsentView>>> HandleAsync(RecordConsent request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == request.GuestId, cancellationToken);
        if (profile is null)
        {
            return GuestErrors.NotFound;
        }

        if (profile.IsErased)
        {
            return GuestErrors.Erased;
        }

        if (GuestInput.CheckConsentType(request.Type) is { } invalid)
        {
            return invalid;
        }

        db.Consents.Add(GuestConsent.Record(tenant.RequireTenantId(), profile.Id, Enum.Parse<ConsentType>(request.Type), request.Granted, DataSource.Staff, user.UserId, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await GuestReader.LatestConsentsAsync(db, profile.Id, cancellationToken));
    }
}

/// <summary>The guest of the stay behind a guest JWT (from the stay history, eventual after check-in).</summary>
internal static class StayGuest
{
    public static async Task<Guid?> OfAsync(GuestsDbContext db, ICurrentGuest guest, CancellationToken cancellationToken) =>
        guest.StayId is { } stayId
            ? await db.History.AsNoTracking().Where(entry => entry.StayId == stayId).Select(entry => (Guid?)entry.GuestId).FirstOrDefaultAsync(cancellationToken)
            : null;
}

internal sealed record GetMyConsents : IQuery<Result<IReadOnlyList<ConsentView>>>;

internal sealed class GetMyConsentsHandler(GuestsDbContext db, ICurrentGuest guest) : IQueryHandler<GetMyConsents, Result<IReadOnlyList<ConsentView>>>
{
    public async Task<Result<IReadOnlyList<ConsentView>>> HandleAsync(GetMyConsents request, CancellationToken cancellationToken) =>
        await StayGuest.OfAsync(db, guest, cancellationToken) is { } guestId
            ? Result.Success(await GuestReader.LatestConsentsAsync(db, guestId, cancellationToken))
            : GuestErrors.NoProfile;
}

/// <summary>The guest decides a consent in the guest app (Source Guest); the latest decision wins.</summary>
internal sealed record SetMyConsent(string Type, bool Granted) : ICommand<Result<IReadOnlyList<ConsentView>>>;

internal sealed class SetMyConsentValidator : AbstractValidator<SetMyConsent>
{
    public SetMyConsentValidator() =>
        RuleFor(request => request.Type).Must(value => Enum.TryParse<ConsentType>(value, out _)).WithMessage("Unknown consent type.");
}

internal sealed class SetMyConsentHandler(GuestsDbContext db, ICurrentGuest guest, ITenantContext tenant, IClock clock) : ICommandHandler<SetMyConsent, Result<IReadOnlyList<ConsentView>>>
{
    public async Task<Result<IReadOnlyList<ConsentView>>> HandleAsync(SetMyConsent request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await StayGuest.OfAsync(db, guest, cancellationToken) is not { } guestId)
        {
            return GuestErrors.NoProfile;
        }

        db.Consents.Add(GuestConsent.Record(tenant.RequireTenantId(), guestId, Enum.Parse<ConsentType>(request.Type), request.Granted, DataSource.Guest, null, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await GuestReader.LatestConsentsAsync(db, guestId, cancellationToken));
    }
}

// ---------- Erasure (GDPR) ----------

/// <summary>
/// Erases a guest's personal data (guests.erase, owner and GM): the profile is anonymised, preferences, consents, stay
/// history and reservation links are deleted, and <see cref="GuestDataErased"/> tells Reservations to anonymise the booker
/// snapshot of every reservation of the guest. Idempotent.
/// </summary>
internal sealed record EraseGuest(Guid GuestId) : ICommand<Result>;

internal sealed class EraseGuestHandler(GuestsDbContext db, IIntegrationEventPublisher publisher, IClock clock) : ICommandHandler<EraseGuest, Result>
{
    public async Task<Result> HandleAsync(EraseGuest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = await db.Profiles.SingleOrDefaultAsync(candidate => candidate.Id == request.GuestId, cancellationToken);
        if (profile is null)
        {
            return GuestErrors.NotFound;
        }

        var reservations = await db.Reservations.Where(link => link.GuestId == profile.Id).ToListAsync(cancellationToken);
        db.Preferences.RemoveRange(await db.Preferences.Where(row => row.GuestId == profile.Id).ToListAsync(cancellationToken));
        db.Consents.RemoveRange(await db.Consents.Where(row => row.GuestId == profile.Id).ToListAsync(cancellationToken));
        db.History.RemoveRange(await db.History.Where(row => row.GuestId == profile.Id).ToListAsync(cancellationToken));
        db.Reservations.RemoveRange(reservations);
        profile.Erase(clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(new GuestDataErased(profile.Id, [.. reservations.Select(link => link.ReservationId)]), cancellationToken);
        return Result.Success();
    }
}

// ---------- Endpoints ----------

internal sealed record PreferenceBody(string Category, string? AllergyTag, string? Department, string Value, string? Allergen);

internal sealed record ConsentBody(string Type, bool Granted);

internal static class GuestEndpoints
{
    public static void MapStaff(IEndpointRouteBuilder endpoints)
    {
        var guests = endpoints.MapGroup("/api/guests").WithTags("Guests");

        guests.MapGet(
                string.Empty,
                async (string? search, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new SearchGuests(search), cancellationToken)).ToHttpResult();
                })
            .WithName("SearchGuests")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Guests.View);

        guests.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetGuest(id), cancellationToken)).ToHttpResult();
                })
            .WithName("GetGuest")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Guests.View);

        guests.MapGet(
                "/by-reservation/{reservationId:guid}",
                async (Guid reservationId, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetReservationGuest(reservationId), cancellationToken)).ToHttpResult();
                })
            .WithName("GetReservationGuest")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Guests.View);

        guests.MapPost(
                "/{id:guid}/preferences",
                async Task<Results<Created<PreferenceView>, ProblemHttpResult>> (Guid id, PreferenceBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                {
                    var result = await dispatcher.SendAsync(new AddPreference(id, body.Category, body.AllergyTag, body.Department, body.Value, body.Allergen), cancellationToken);
                    return result.IsFailure ? result.Error.ToProblem() : TypedResults.Created($"/api/guests/{id}", result.Value);
                })
            .WithName("AddGuestPreference")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Reservations.Modify);

        guests.MapDelete(
                "/{id:guid}/preferences/{preferenceId:guid}",
                async (Guid id, Guid preferenceId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new RemovePreference(id, preferenceId), cancellationToken)).ToHttpResult())
            .WithName("RemoveGuestPreference")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Reservations.Modify);

        guests.MapPost(
                "/{id:guid}/consents",
                async (Guid id, ConsentBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new RecordConsent(id, body.Type, body.Granted), cancellationToken)).ToHttpResult())
            .WithName("RecordGuestConsent")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Reservations.Modify);

        guests.MapPost(
                "/{id:guid}/erasure",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new EraseGuest(id), cancellationToken)).ToHttpResult())
            .WithName("EraseGuest")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Guests.Erase);
    }

    /// <summary>The guest's own consents in the guest app (<c>guest.consents.manage</c>).</summary>
    public static void MapGuest(IEndpointRouteBuilder endpoints)
    {
        var consents = endpoints.MapGroup("/api/guest/consents").WithTags("Guest");

        consents.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetMyConsents(), cancellationToken)).ToHttpResult();
                })
            .WithName("GetMyConsents")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireGuestCapability(GuestCapabilities.ConsentsManage);

        consents.MapPut(
                string.Empty,
                async (ConsentBody body, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.SendAsync(new SetMyConsent(body.Type, body.Granted), cancellationToken)).ToHttpResult();
                })
            .WithName("SetMyConsent")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireGuestCapability(GuestCapabilities.ConsentsManage);
    }

    private static void NoStore(HttpContext http) => http.Response.Headers.CacheControl = "no-store";
}
