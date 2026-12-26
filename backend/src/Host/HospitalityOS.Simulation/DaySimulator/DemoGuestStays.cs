using System.Collections.Concurrent;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// The stay each demo hotel keeps for the demo's guest role (ADR-0032 §4): the simulator never checks it out, moves it,
/// settles it or acts as its guest. It is pinned by id the first time it is needed — when the visitor opens the guest app
/// or a scenario starts — as the first stay in house by room number, and stays pinned while it is in house, so check-ins
/// and check-outs of other rooms never shift it to another stay. In process memory, like the timelines (single API
/// instance, ADR-0032 "Single instance only"); after a restart it is pinned again by the same rule.
/// </summary>
public sealed class DemoGuestStays
{
    private readonly ConcurrentDictionary<TenantId, Guid> _pinned = new();

    /// <summary>
    /// The demo guest's stay among <paramref name="inHouse"/>: the pinned one while it is still in house, otherwise the
    /// first by room number, pinned from now on. <see langword="null"/> when nobody is in house.
    /// </summary>
    public JsonElement? Resolve(TenantId tenant, IEnumerable<JsonElement> inHouse)
    {
        var stays = inHouse.OrderBy(ScenarioContext.RoomNumber, StringComparer.Ordinal).ToList();
        if (_pinned.TryGetValue(tenant, out var pinned) && stays.FirstOrDefault(stay => Id(stay) == pinned) is { ValueKind: JsonValueKind.Object } kept)
        {
            return kept;
        }

        if (stays.Count == 0)
        {
            return null;
        }

        _pinned[tenant] = Id(stays[0]);
        return stays[0];
    }

    /// <summary>The sandbox is gone.</summary>
    public void Forget(TenantId tenant) => _pinned.TryRemove(tenant, out _);

    private static Guid Id(JsonElement stay) => stay.GetProperty("id").GetGuid();
}
