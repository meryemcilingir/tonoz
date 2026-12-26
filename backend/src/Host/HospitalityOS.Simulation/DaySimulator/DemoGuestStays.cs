using System.Text.Json;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// The stay each demo hotel keeps for the demo's guest role (ADR-0032 §4): the simulator never checks it out, moves it,
/// settles it or acts as its guest. It is pinned by id the first time it is needed — when the visitor opens the guest app
/// or a scenario starts — as the first stay in house by room number, and stays pinned while it is in house, so check-ins
/// and check-outs of other rooms never shift it to another stay. The pin is stored in the database
/// (<c>platform.demo_guest_stays</c>, through Platform's <see cref="IDemoSandboxAccess"/>), so an API restart never pins a
/// different stay (owner, 2026-12-26).
/// </summary>
public sealed class DemoGuestStays(IServiceScopeFactory scopes)
{
    /// <summary>
    /// The demo guest's stay among <paramref name="inHouse"/>: the pinned one while it is still in house, otherwise the
    /// first by room number, pinned from now on. <see langword="null"/> when nobody is in house, or when the pin could
    /// not be made (not a live sandbox tenant) — callers then act on no stay at all.
    /// </summary>
    public async Task<JsonElement?> ResolveAsync(TenantId tenant, IEnumerable<JsonElement> inHouse, CancellationToken cancellationToken)
    {
        var stays = inHouse.OrderBy(ScenarioContext.RoomNumber, StringComparer.Ordinal).ToList();
        await using var scope = scopes.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<IDemoSandboxAccess>();
        var pinned = await access.DemoGuestStayAsync(tenant, cancellationToken).ConfigureAwait(false);
        if (pinned is { } kept && Find(stays, kept) is { } stillInHouse)
        {
            return stillInHouse;
        }

        if (stays.Count == 0)
        {
            return null;
        }

        // Two callers at once (the guest QR and a run starting) end with one pin: the answer is the stay pinned afterwards.
        var now = await access.PinDemoGuestStayAsync(tenant, pinned, Id(stays[0]), cancellationToken).ConfigureAwait(false);
        return now is { } chosen ? Find(stays, chosen) : null;
    }

    private static JsonElement? Find(List<JsonElement> stays, Guid id) =>
        stays.FirstOrDefault(stay => Id(stay) == id) is { ValueKind: JsonValueKind.Object } found ? found : null;

    private static Guid Id(JsonElement stay) => stay.GetProperty("id").GetGuid();
}
