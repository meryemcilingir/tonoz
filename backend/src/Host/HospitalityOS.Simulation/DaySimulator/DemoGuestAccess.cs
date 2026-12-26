using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>The guest app of the demo's guest: a check-in QR (link and SVG) for the stay the simulator leaves to the visitor.</summary>
public sealed record DemoGuestAccessResponse(string Url, string QrSvg, DateTimeOffset ExpiresAt, string RoomNumber);

/// <summary>
/// The demo's guest role (task 3.12): reception shows the check-in QR of the demo guest's stay (<see cref="DemoGuestStays"/>:
/// the first in house by room number, then pinned) — the stay the Hotel Day Simulator never touches — through the real endpoint, as the sandbox's receptionist.
/// The visitor opens the guest app with it in a new tab or scans it with a phone; the guest app itself is never framed (its
/// <c>frame-ancestors 'none'</c> stays). A new QR replaces the previous one of that stay (ADR-0022 §8).
/// </summary>
public sealed class DemoGuestAccess(ISimulationTransport transport, IServiceScopeFactory scopes, PlatformClock clock, DemoGuestStays pins)
{
    public async Task<DemoGuestAccessResponse?> IssueAsync(TenantId hotel, CancellationToken cancellationToken)
    {
        using var http = transport.CreateClient();
        var reception = new ActorClient(http, scopes, clock, hotel, Guid.CreateVersion7());
        var stays = await reception.SendAsync(Actors.Reception, HttpMethod.Get, "/api/stays", null, null, cancellationToken).ConfigureAwait(false);
        if (!stays.IsSuccess || await pins.ResolveAsync(hotel, stays.Body.EnumerateArray(), cancellationToken).ConfigureAwait(false) is not { } stay)
        {
            return null;
        }

        var qr = await reception.SendAsync(Actors.Reception, HttpMethod.Post, $"/api/stays/{stay.GetProperty("id").GetGuid()}/guest-access", new { }, null, cancellationToken).ConfigureAwait(false);
        return qr.IsSuccess
            ? new DemoGuestAccessResponse(
                qr.Body.GetProperty("url").GetString()!,
                qr.Body.GetProperty("qrSvg").GetString()!,
                qr.Body.GetProperty("expiresAt").GetDateTimeOffset(),
                ScenarioContext.RoomNumber(stay))
            : null;
    }
}
