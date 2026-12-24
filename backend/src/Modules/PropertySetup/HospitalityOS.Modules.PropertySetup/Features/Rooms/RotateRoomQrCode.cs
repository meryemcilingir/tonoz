using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.PropertySetup.Features.Common;
using HospitalityOS.Modules.PropertySetup.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.PropertySetup.Features.Rooms;

/// <summary>A room's new static QR (G2 path b): the link with the code and its SVG, shown once and never stored.</summary>
internal sealed record RoomQrCodeResponse(Guid RoomId, string Number, string Url, string QrSvg);

/// <summary>
/// Gives the room a new random static code (ADR-0022) — for its printed card — and answers the code's link once; only
/// the hash is stored and the previous card stops working. Active rooms only. Audited as a room update.
/// </summary>
internal sealed record RotateRoomQrCode(RoomId Id) : ICommand<Result<RoomQrCodeResponse>>;

internal sealed class RotateRoomQrCodeHandler(PropertySetupDbContext db, ITenantContext tenant, GuestLinks links, IClock clock)
    : ICommandHandler<RotateRoomQrCode, Result<RoomQrCodeResponse>>
{
    public async Task<Result<RoomQrCodeResponse>> HandleAsync(RotateRoomQrCode request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var room = await db.Rooms.SingleOrDefaultAsync(candidate => candidate.Id == request.Id && candidate.PropertyId == propertyId, cancellationToken);
        if (room is null)
        {
            return PropertySetupErrors.RoomNotFound;
        }

        if (!room.IsActive)
        {
            return PropertySetupErrors.RoomInactive;
        }

        var code = room.RotateQrCode(clock);
        await db.SaveChangesAsync(cancellationToken);
        var link = links.ForRoomCode(code);
        return new RoomQrCodeResponse(room.Id.Value, room.Number, link.Url, link.QrSvg);
    }
}

internal static class RotateRoomQrCodeEndpoint
{
    /// <summary><c>POST /api/rooms/{id}/qr-code</c> (property.setup.manage): 200 with the new link and QR; <c>no-store</c>.</summary>
    public static void Map(IEndpointRouteBuilder rooms) =>
        rooms.MapPost(
                "/{id:guid}/qr-code",
                async (Guid id, IDispatcher dispatcher, HttpContext http, CancellationToken cancellationToken) =>
                {
                    http.Response.Headers.CacheControl = "no-store";
                    return (await dispatcher.SendAsync(new RotateRoomQrCode(new RoomId(id)), cancellationToken)).ToHttpResult();
                })
            .WithName("RotateRoomQrCode")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.PropertySetup.Manage);
}
