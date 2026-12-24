using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.FrontDesk.Domain.GuestAccess;
using HospitalityOS.Modules.FrontDesk.Domain.Stays;
using HospitalityOS.Modules.FrontDesk.Features.Common;
using HospitalityOS.Modules.FrontDesk.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.FrontDesk.Features.GuestAccess;

/// <summary>Expected failures of guest access (codes <c>guest.*</c>). Messages speak to the guest or the receptionist.</summary>
internal static class GuestAccessErrors
{
    public static readonly Error AccessInvalid = Error.Unauthorized(
        "guest.access_invalid",
        "This guest link is not valid any more. Please contact reception.");

    public static readonly Error RoomUnknown = Error.NotFound("guest.room_unknown", "This room code is not known. Please contact reception.");

    public static readonly Error NoStayInRoom = Error.BusinessRule(
        "guest.no_stay_in_room",
        "There is no guest checked in to this room at the moment. Please contact reception.");

    public static readonly Error VerificationFailed = Error.Unauthorized(
        "guest.verification_failed",
        "The last name does not match the guest of this room.");

    /// <summary>Answered as 429 with <c>Retry-After</c> (there is no error category for it).</summary>
    public const string VerificationThrottledCode = "guest.verification_throttled";
}

/// <summary>The guest access token table as a tenant locator (ADR-0022).</summary>
internal static class GuestAccessLocator
{
    public const string Name = "frontdesk.guest-access-token";

    public static readonly TenantLocatorTable Table = new(Name, FrontDeskDbContext.Schema, "guest_access_tokens", "token_hash");
}

/// <summary>A new check-in QR (G2 path a): the guest link with the token and its SVG, shown once.</summary>
internal sealed record GuestAccessQrResponse(string Url, string QrSvg, DateTimeOffset ExpiresAt);

/// <summary>A guest session: the short guest JWT; after a room verification also the device token to keep.</summary>
internal sealed record GuestSessionResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string? DeviceToken);

/// <summary>What a scanned static room QR leads to: <c>verify</c> (ask for the last name) or <c>no-stay</c> (contact reception).</summary>
internal sealed record GuestRoomEntryResponse(string Status);

/// <summary>The guest's hotel, as the guest app shows it (task 3.2): name, check-in/out times, time zone, accent colours.</summary>
internal sealed record GuestHotelResponse(string Name, TimeOnly CheckInTime, TimeOnly CheckOutTime, string TimeZoneId, string? AccentLight, string? AccentDark);

/// <summary>The guest's own stay, as the guest app shows it.</summary>
internal sealed record GuestStayResponse(string? RoomNumber, DateOnly Arrival, DateOnly ExpectedDeparture);

// ---------- IssueGuestAccess (staff) ----------

/// <summary>
/// G2 path a: a new guest access token for an in-house stay, answered once as a link and a QR for the guest to scan
/// (shown right after check-in and on the stay). A stay has at most one check-in QR: a new one revokes the previous
/// one (and the session of whoever scanned it, at their next request); devices verified through the room QR stay.
/// </summary>
internal sealed record IssueGuestAccess(Guid StayId) : ICommand<Result<GuestAccessQrResponse>>;

internal sealed class IssueGuestAccessHandler(FrontDeskDbContext db, StayOperations operations, GuestLinks links, ICurrentUser user, IClock clock)
    : ICommandHandler<IssueGuestAccess, Result<GuestAccessQrResponse>>
{
    public async Task<Result<GuestAccessQrResponse>> HandleAsync(IssueGuestAccess request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await operations.InHouseStayAsync(request.StayId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var stay = found.Value;
        var now = clock.UtcNow;
        var active = await db.GuestAccessTokens
            .Where(token => token.StayId == stay.Id && token.RevokedAt == null && token.ExpiresAt > now)
            .ToListAsync(cancellationToken);
        foreach (var previous in active.Where(token => token.Channel == GuestAccessChannel.CheckInQr))
        {
            previous.Revoke(GuestAccessRevocation.Replaced, now);
        }

        var (issued, secret) = GuestAccessToken.Issue(stay.TenantId, stay.PropertyId, stay.Id, GuestAccessChannel.CheckInQr, user.UserId, now);
        db.GuestAccessTokens.Add(issued);
        await db.SaveChangesAsync(cancellationToken);
        var link = links.ForAccessToken(secret);
        return new GuestAccessQrResponse(link.Url, link.QrSvg, issued.ExpiresAt);
    }
}

// ---------- RevokeGuestAccess (staff) ----------

/// <summary>Reception ends every guest access of an in-house stay at once (lost phone, wrong person). Idempotent.</summary>
internal sealed record RevokeGuestAccess(Guid StayId) : ICommand<Result>;

internal sealed class RevokeGuestAccessHandler(FrontDeskDbContext db, StayOperations operations, IClock clock) : ICommandHandler<RevokeGuestAccess, Result>
{
    public async Task<Result> HandleAsync(RevokeGuestAccess request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await operations.InHouseStayAsync(request.StayId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        await GuestAccessTokens.RevokeAllAsync(db, found.Value.Id, GuestAccessRevocation.RevokedByStaff, clock.UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Token steps shared by check-out, revocation and the guest flows.</summary>
internal static class GuestAccessTokens
{
    /// <summary>G1: revokes every active token of the stay (tracked; the caller saves in its transaction).</summary>
    public static async Task RevokeAllAsync(FrontDeskDbContext db, Guid stayId, GuestAccessRevocation reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var tokens = await db.GuestAccessTokens.Where(token => token.StayId == stayId && token.RevokedAt == null).ToListAsync(cancellationToken);
        foreach (var token in tokens)
        {
            token.Revoke(reason, now);
        }
    }

    /// <summary>The active token with <paramref name="secret"/> in the current tenant, with its in-house stay.</summary>
    public static async Task<(GuestAccessToken Token, Stay Stay)?> FindActiveAsync(FrontDeskDbContext db, string secret, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length > GuestSecret.MaxLength)
        {
            return null;
        }

        var hash = GuestSecret.Hash(secret);
        var token = await db.GuestAccessTokens.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.TokenHash == hash, cancellationToken);
        if (token is null || !token.IsActive(now))
        {
            return null;
        }

        var stay = await db.Stays.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == token.StayId, cancellationToken);
        return stay is { IsInHouse: true } ? (token, stay) : null;
    }
}

// ---------- StartGuestSession (guest, anonymous) ----------

/// <summary>
/// Exchanges a guest access token (check-in QR or device token) for a short guest JWT (ADR-0022). The endpoint has
/// entered the token's tenant through the locator; here the token is read under RLS: active and its stay in house (G1).
/// </summary>
internal sealed record StartGuestSession(string Token) : IQuery<Result<GuestSessionResponse>>;

internal sealed class StartGuestSessionHandler(FrontDeskDbContext db, GuestTokenIssuer issuer, IClock clock) : IQueryHandler<StartGuestSession, Result<GuestSessionResponse>>
{
    public async Task<Result<GuestSessionResponse>> HandleAsync(StartGuestSession request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await GuestAccessTokens.FindActiveAsync(db, request.Token, clock.UtcNow, cancellationToken) is not var (token, stay))
        {
            return GuestAccessErrors.AccessInvalid;
        }

        var jwt = issuer.Issue(stay.TenantId, stay.PropertyId, stay.Id, token.Id);
        return new GuestSessionResponse(jwt.Token, jwt.ExpiresAt, DeviceToken: null);
    }
}

// ---------- GetGuestRoomEntry (guest, anonymous) ----------

/// <summary>G2 path b, first step: does the scanned room have a guest in house? The endpoint has entered the code's tenant.</summary>
internal sealed record GetGuestRoomEntry(string RoomCode) : IQuery<Result<GuestRoomEntryResponse>>;

internal sealed class GetGuestRoomEntryHandler(FrontDeskDbContext db, IPropertySetupApi setup) : IQueryHandler<GetGuestRoomEntry, Result<GuestRoomEntryResponse>>
{
    public async Task<Result<GuestRoomEntryResponse>> HandleAsync(GetGuestRoomEntry request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await setup.FindRoomByQrCodeAsync(request.RoomCode, cancellationToken) is not { } room)
        {
            return GuestAccessErrors.RoomUnknown;
        }

        var inHouse = await db.Stays.AnyAsync(stay => stay.CurrentRoomId == room.Id && stay.Status == StayStatus.InHouse, cancellationToken);
        return new GuestRoomEntryResponse(inHouse ? "verify" : "no-stay");
    }
}

// ---------- VerifyRoomGuest (guest, anonymous) ----------

internal enum RoomVerificationResult
{
    Verified,
    RoomUnknown,
    NoStay,
    Failed,
    Throttled,
}

/// <summary>The outcome of a verification; a failure is a successful command so its record commits (ADR-0013 §6 pattern).</summary>
internal sealed record RoomVerificationOutcome(RoomVerificationResult Result, GuestSessionResponse? Session = null, TimeSpan? RetryAfter = null);

/// <summary>
/// G2 path b: the static room QR plus the last name of the stay's booker → a device token and a guest JWT (G3: the stay in
/// the room <b>now</b>, so the previous guest of the room never matches). G4: five failures within 15 minutes lock the
/// room's verification, whatever IP they come from; the per-IP limit sits on the endpoint.
/// </summary>
internal sealed record VerifyRoomGuest(string RoomCode, string LastName) : ICommand<Result<RoomVerificationOutcome>>;

internal sealed class VerifyRoomGuestValidator : AbstractValidator<VerifyRoomGuest>
{
    public VerifyRoomGuestValidator()
    {
        RuleFor(request => request.RoomCode).NotEmpty().MaximumLength(GuestSecret.MaxLength);
        RuleFor(request => request.LastName).NotEmpty().MaximumLength(100);
    }
}

internal sealed class VerifyRoomGuestHandler(
    FrontDeskDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IReservationsApi reservations,
    GuestTokenIssuer issuer,
    IClock clock)
    : ICommandHandler<VerifyRoomGuest, Result<RoomVerificationOutcome>>
{
    public async Task<Result<RoomVerificationOutcome>> HandleAsync(VerifyRoomGuest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;
        if (await setup.FindRoomByQrCodeAsync(request.RoomCode, cancellationToken) is not { } room)
        {
            return new RoomVerificationOutcome(RoomVerificationResult.RoomUnknown);
        }

        var failures = await GuestVerificationLock.FailuresAsync(db, room.Id.Value, now, cancellationToken);
        if (failures.Count >= GuestVerificationFailure.Limit)
        {
            var retryAfter = failures[^GuestVerificationFailure.Limit] + GuestVerificationFailure.Window - now;
            return new RoomVerificationOutcome(RoomVerificationResult.Throttled, RetryAfter: retryAfter > TimeSpan.Zero ? retryAfter : TimeSpan.FromSeconds(1));
        }

        var stay = await db.Stays.SingleOrDefaultAsync(candidate => candidate.CurrentRoomId == room.Id && candidate.Status == StayStatus.InHouse, cancellationToken);
        if (stay is null)
        {
            return new RoomVerificationOutcome(RoomVerificationResult.NoStay);
        }

        if (!await reservations.BookerLastNameMatchesAsync(stay.ReservationId, request.LastName, cancellationToken))
        {
            db.GuestVerificationFailures.Add(GuestVerificationFailure.Record(tenant.RequireTenantId(), stay.PropertyId, room.Id.Value, now));
            await db.SaveChangesAsync(cancellationToken);
            return new RoomVerificationOutcome(RoomVerificationResult.Failed);
        }

        // One token per device; a stay at its limit gives up its oldest verified device instead of refusing the guest.
        var devices = await db.GuestAccessTokens
            .Where(token => token.StayId == stay.Id && token.Channel == GuestAccessChannel.RoomQrVerified && token.RevokedAt == null && token.ExpiresAt > now)
            .OrderBy(token => token.IssuedAt)
            .ToListAsync(cancellationToken);
        foreach (var oldest in devices.Take(devices.Count - GuestAccessToken.MaxActivePerStay + 1))
        {
            oldest.Revoke(GuestAccessRevocation.Replaced, now);
        }

        var (issued, secret) = GuestAccessToken.Issue(stay.TenantId, stay.PropertyId, stay.Id, GuestAccessChannel.RoomQrVerified, issuedBy: null, now);
        db.GuestAccessTokens.Add(issued);
        await db.SaveChangesAsync(cancellationToken);
        var jwt = issuer.Issue(stay.TenantId, stay.PropertyId, stay.Id, issued.Id);
        return new RoomVerificationOutcome(RoomVerificationResult.Verified, new GuestSessionResponse(jwt.Token, jwt.ExpiresAt, secret));
    }
}

/// <summary>The G4 lock of a room's verification: failures in the window, after the room's last release by reception.</summary>
internal static class GuestVerificationLock
{
    /// <summary>The times of the failures that count now, oldest first; five or more lock the room.</summary>
    public static async Task<List<DateTimeOffset>> FailuresAsync(FrontDeskDbContext db, Guid roomId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - GuestVerificationFailure.Window;
        var released = await db.GuestVerificationReleases
            .Where(release => release.RoomId == roomId && release.ReleasedAt > since)
            .MaxAsync(release => (DateTimeOffset?)release.ReleasedAt, cancellationToken);
        var from = released ?? since;
        return await db.GuestVerificationFailures
            .Where(failure => failure.RoomId == roomId && failure.FailedAt > from)
            .OrderBy(failure => failure.FailedAt)
            .Select(failure => failure.FailedAt)
            .ToListAsync(cancellationToken);
    }
}

// ---------- ReleaseGuestVerificationLock (staff) ----------

/// <summary>
/// G4: reception lifts the verification lock of the room an in-house stay is in (the guest is at the desk; someone
/// guessed names on the room's card). Failures so far stop counting; audited when there was anything to release.
/// Idempotent: a room without failures in the window is left as it is. The check-in QR never depends on the lock.
/// </summary>
internal sealed record ReleaseGuestVerificationLock(Guid StayId) : ICommand<Result>;

internal sealed class ReleaseGuestVerificationLockHandler(FrontDeskDbContext db, StayOperations operations, ICurrentUser user, IClock clock)
    : ICommandHandler<ReleaseGuestVerificationLock, Result>
{
    public async Task<Result> HandleAsync(ReleaseGuestVerificationLock request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await operations.InHouseStayAsync(request.StayId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var stay = found.Value;
        var now = clock.UtcNow;
        var failures = await GuestVerificationLock.FailuresAsync(db, stay.CurrentRoomId.Value, now, cancellationToken);
        if (failures.Count == 0)
        {
            return Result.Success();
        }

        db.GuestVerificationReleases.Add(GuestVerificationRelease.Record(stay.TenantId, stay.PropertyId, stay.CurrentRoomId.Value, stay.Id, failures.Count, user.UserId, now));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---------- GetGuestStay (guest) ----------

/// <summary>The guest's own stay (guest.stay.view); the stay comes from the guest JWT, never from the request.</summary>
internal sealed record GetGuestStay : IQuery<Result<GuestStayResponse>>;

internal sealed class GetGuestStayHandler(FrontDeskDbContext db, ICurrentGuest guest, ITenantContext tenant, IPropertySetupApi setup) : IQueryHandler<GetGuestStay, Result<GuestStayResponse>>
{
    public async Task<Result<GuestStayResponse>> HandleAsync(GetGuestStay request, CancellationToken cancellationToken)
    {
        var stay = guest.StayId is { } stayId && tenant.PropertyId is { } propertyId
            ? await db.Stays.AsNoTracking().SingleOrDefaultAsync(
                candidate => candidate.Id == stayId && candidate.PropertyId == propertyId && candidate.Status == StayStatus.InHouse,
                cancellationToken)
            : null;
        if (stay is null)
        {
            return GuestAccessErrors.AccessInvalid;
        }

        var number = (await setup.GetRoomsAsync(stay.PropertyId, cancellationToken)).SingleOrDefault(room => room.Id == stay.CurrentRoomId)?.Number;
        return new GuestStayResponse(number, stay.Arrival, stay.ExpectedDeparture);
    }
}

// ---------- GetGuestHotel (guest) ----------

/// <summary>The hotel of the guest's stay (guest.stay.view, task 3.2): the property of the guest JWT, never a request value.</summary>
internal sealed record GetGuestHotel : IQuery<Result<GuestHotelResponse>>;

internal sealed class GetGuestHotelHandler(ITenantContext tenant, IPropertySetupApi setup, HospitalityOS.Modules.Platform.Contracts.IPropertyRegistry registry)
    : IQueryHandler<GetGuestHotel, Result<GuestHotelResponse>>
{
    public async Task<Result<GuestHotelResponse>> HandleAsync(GetGuestHotel request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId
            || await registry.GetProfileAsync(propertyId, cancellationToken) is not { } profile
            || await setup.GetSettingsAsync(propertyId, cancellationToken) is not { } settings)
        {
            return GuestAccessErrors.AccessInvalid;
        }

        return new GuestHotelResponse(profile.Name, settings.CheckInTime, settings.CheckOutTime, settings.TimeZoneId, profile.AccentLight, profile.AccentDark);
    }
}

// ---------- IsGuestAccessActive (per guest request) ----------

/// <summary>Is the guest access token behind a guest JWT still active: not revoked or expired, its stay in house (G1)?</summary>
internal sealed record IsGuestAccessActive(Guid AccessTokenId, Guid StayId) : IQuery<Result<bool>>;

internal sealed class IsGuestAccessActiveHandler(FrontDeskDbContext db, ITenantContext tenant, IClock clock) : IQueryHandler<IsGuestAccessActive, Result<bool>>
{
    public async Task<Result<bool>> HandleAsync(IsGuestAccessActive request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return false;
        }

        // Tenant by RLS and the query filter; property explicitly: a JWT naming another property of the tenant gets nothing.
        var now = clock.UtcNow;
        return await db.GuestAccessTokens.AsNoTracking().AnyAsync(
            token => token.Id == request.AccessTokenId
                && token.StayId == request.StayId
                && token.PropertyId == propertyId
                && token.RevokedAt == null
                && token.ExpiresAt > now
                && db.Stays.Any(stay => stay.Id == token.StayId && stay.Status == StayStatus.InHouse),
            cancellationToken);
    }
}

/// <summary><see cref="IGuestAccessValidator"/>: one read-only unit of work before the guest endpoint's own (like the permission check).</summary>
internal sealed class GuestAccessValidator(IDispatcher dispatcher) : IGuestAccessValidator
{
    public async Task<bool> IsActiveAsync(Guid accessTokenId, Guid stayId, CancellationToken cancellationToken)
    {
        var result = await dispatcher.QueryAsync(new IsGuestAccessActive(accessTokenId, stayId), cancellationToken);
        return result.IsSuccess && result.Value;
    }
}

// ---------- Endpoints ----------

internal sealed record GuestSessionBody(string Token);

internal sealed record GuestRoomEntryBody(string RoomCode);

internal sealed record GuestRoomVerificationBody(string RoomCode, string LastName);

internal static class GuestAccessEndpoints
{
    private const string AnonymousGuestEntry = "Guest entry (ADR-0022): the guest proves a stay-bound secret here; the tenant is located from it, rate-limited per IP";

    /// <summary>
    /// Staff: <c>POST /api/stays/{id}/guest-access</c> (a new check-in QR), <c>DELETE /api/stays/{id}/guest-access</c>
    /// (revoke all) and <c>DELETE /api/stays/{id}/guest-verification-lock</c> (release the room's G4 lock), all
    /// <c>stays.check-in</c>.
    /// </summary>
    public static void MapStaff(IEndpointRouteBuilder stays)
    {
        stays.MapPost(
                "/{id:guid}/guest-access",
                async (Guid id, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    http.Response.Headers.CacheControl = "no-store";
                    return (await dispatcher.SendAsync(new IssueGuestAccess(id), cancellationToken)).ToHttpResult();
                })
            .WithName("IssueGuestAccess")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Stays.CheckIn);

        stays.MapDelete(
                "/{id:guid}/guest-access",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new RevokeGuestAccess(id), cancellationToken)).ToHttpResult())
            .WithName("RevokeGuestAccess")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Stays.CheckIn);

        stays.MapDelete(
                "/{id:guid}/guest-verification-lock",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ReleaseGuestVerificationLock(id), cancellationToken)).ToHttpResult())
            .WithName("ReleaseGuestVerificationLock")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Stays.CheckIn);
    }

    /// <summary>
    /// Guests, under <c>/api/guest</c>: <c>POST sessions</c>, <c>POST room-entry</c>, <c>POST room-entry/verifications</c>
    /// (anonymous, rate-limited per IP, secrets only in the body) and <c>GET stay</c> and <c>GET hotel</c> (guest.stay.view). Every answer is
    /// <c>no-store</c>.
    /// </summary>
    public static void MapGuest(IEndpointRouteBuilder guest)
    {
        guest.MapPost(
                "/sessions",
                async Task<Results<Ok<GuestSessionResponse>, ProblemHttpResult>> (GuestSessionBody body, ITenantLocator locator, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    if (!IsSecret(body.Token) || !await locator.EnterAsync(GuestAccessLocator.Name, GuestSecret.Hash(body.Token), cancellationToken))
                    {
                        return GuestAccessErrors.AccessInvalid.ToProblem();
                    }

                    return (await dispatcher.QueryAsync(new StartGuestSession(body.Token), cancellationToken)).ToHttpResult();
                })
            .WithName("StartGuestSession")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.GuestSessions)
            .AllowAnonymousWithoutPermission(AnonymousGuestEntry);

        guest.MapPost(
                "/room-entry",
                async Task<Results<Ok<GuestRoomEntryResponse>, ProblemHttpResult>> (GuestRoomEntryBody body, IRoomQrCodeLocator locator, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    if (!IsSecret(body.RoomCode) || !await locator.EnterTenantAsync(body.RoomCode, cancellationToken))
                    {
                        return GuestAccessErrors.RoomUnknown.ToProblem();
                    }

                    return (await dispatcher.QueryAsync(new GetGuestRoomEntry(body.RoomCode), cancellationToken)).ToHttpResult();
                })
            .WithName("GetGuestRoomEntry")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.GuestRoomEntries)
            .AllowAnonymousWithoutPermission(AnonymousGuestEntry);

        guest.MapPost(
                "/room-entry/verifications",
                async Task<Results<Ok<GuestSessionResponse>, ProblemHttpResult>> (GuestRoomVerificationBody body, IRoomQrCodeLocator locator, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    if (!IsSecret(body.RoomCode) || !await locator.EnterTenantAsync(body.RoomCode, cancellationToken))
                    {
                        return GuestAccessErrors.RoomUnknown.ToProblem();
                    }

                    var result = await dispatcher.SendAsync(new VerifyRoomGuest(body.RoomCode, body.LastName ?? string.Empty), cancellationToken);
                    if (result.IsFailure)
                    {
                        return result.Error.ToProblem();
                    }

                    var outcome = result.Value;
                    return outcome.Result switch
                    {
                        RoomVerificationResult.Verified => TypedResults.Ok(outcome.Session!),
                        RoomVerificationResult.RoomUnknown => GuestAccessErrors.RoomUnknown.ToProblem(),
                        RoomVerificationResult.NoStay => GuestAccessErrors.NoStayInRoom.ToProblem(),
                        RoomVerificationResult.Failed => GuestAccessErrors.VerificationFailed.ToProblem(),
                        _ => Throttled(http, outcome.RetryAfter ?? GuestVerificationFailure.Window),
                    };
                })
            .WithName("VerifyRoomGuest")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.GuestRoomEntries)
            .AllowAnonymousWithoutPermission(AnonymousGuestEntry);

        guest.MapGet(
                "/stay",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetGuestStay(), cancellationToken)).ToHttpResult();
                })
            .WithName("GetGuestStay")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.StayView);

        guest.MapGet(
                "/hotel",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    NoStore(http);
                    return (await dispatcher.QueryAsync(new GetGuestHotel(), cancellationToken)).ToHttpResult();
                })
            .WithName("GetGuestHotel")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireGuestCapability(GuestCapabilities.StayView);
    }

    private static bool IsSecret(string? value) => !string.IsNullOrEmpty(value) && value.Length <= GuestSecret.MaxLength;

    private static void NoStore(HttpContext http) => http.Response.Headers.CacheControl = "no-store";

    private static ProblemHttpResult Throttled(HttpContext http, TimeSpan retryAfter)
    {
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Detail = "Too many attempts for this room. Please wait a few minutes or contact reception.",
        };
        problem.Extensions[ErrorHttpMapping.CodeExtension] = GuestAccessErrors.VerificationThrottledCode;
        return TypedResults.Problem(problem);
    }
}
