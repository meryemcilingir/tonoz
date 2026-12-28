using System.Globalization;
using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Text;
using HospitalityOS.Modules.Guests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Guests.Features;

/// <summary>
/// Task 5.9: the group's guest profiles as CSV (<c>guests.export</c>, OW and GM): name, e-mail, phone, language, VIP level,
/// created. Personal data leaves the system: every export is a security event with the count. Erased profiles hold no
/// data any more and are left out. No ids, no preferences or consents.
/// </summary>
internal sealed record ExportGuests : IQuery<Result<string>>;

internal sealed class ExportGuestsHandler(GuestsDbContext db, ITenantContext tenant, ICurrentUser user, ISecurityEventLog security) : IQueryHandler<ExportGuests, Result<string>>
{
    public static readonly string[] Header = ["firstName", "lastName", "email", "phone", "language", "vipLevel", "createdAt"];

    public async Task<Result<string>> HandleAsync(ExportGuests request, CancellationToken cancellationToken)
    {
        var tenantId = tenant.RequireTenantId();
        var guests = await db.Profiles.AsNoTracking()
            .Where(profile => profile.ErasedAt == null)
            .OrderBy(profile => profile.LastName).ThenBy(profile => profile.FirstName).ThenBy(profile => profile.Id)
            .Take(50_000)
            .ToListAsync(cancellationToken);
        await security.RecordAsync(new SecurityEvent(SecurityEventKinds.GuestsExported, user.UserId?.Value, tenantId.Value, guests.Count.ToString(CultureInfo.InvariantCulture)), cancellationToken);
        return Csv.Write(
        [
            Header,
            .. guests.Select(profile => (IReadOnlyList<string?>)
            [
                profile.FirstName, profile.LastName, profile.Email, profile.Phone, profile.Language,
                profile.VipLevel.ToString(CultureInfo.InvariantCulture), profile.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ]),
        ]);
    }
}

internal static class GuestCsvEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet(
                "/api/guests/export",
                async (IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    var csv = await dispatcher.QueryAsync(new ExportGuests(), cancellationToken);
                    http.Response.Headers.CacheControl = "no-store";
                    return csv.IsSuccess ? Results.Text(csv.Value, "text/csv; charset=utf-8") : csv.Error.ToProblem();
                })
            .WithTags("Guests")
            .WithName("ExportGuests")
            .Produces<string>(StatusCodes.Status200OK, "text/csv")
            .RequirePermission(Permissions.Guests.Export);
}
