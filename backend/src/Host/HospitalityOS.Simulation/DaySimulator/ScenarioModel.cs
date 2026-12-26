using System.Globalization;
using System.Text.Json;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// One timed step of a scenario (demo-and-simulation.md §6): at <see cref="At"/> after the scenario's start (virtual
/// time), <see cref="Actor"/> does what <see cref="Run"/> does through the real endpoints and answers a short outcome —
/// room numbers and status codes, never ids or times, so two replays can be compared line by line.
/// </summary>
public sealed record ScenarioStep(TimeSpan At, string Key, string Actor, string Description, Func<ScenarioContext, CancellationToken, Task<string>> Run);

/// <summary>A scripted part of a hotel day. Steps are in time order; <see cref="Duration"/> is the last step's time.</summary>
public sealed record Scenario(string Key, IReadOnlyList<ScenarioStep> Steps)
{
    public TimeSpan Duration => Steps.Count == 0 ? TimeSpan.Zero : Steps[^1].At;
}

/// <summary>What one step did: the replay test compares these between runs.</summary>
public sealed record StepRecord(int Index, string Key, string Actor, TimeSpan At, string Outcome)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Index:00} +{At:hh\\:mm} {Actor,-6} {Key}: {Outcome}");
}

/// <summary>The actors of the scenarios: the seeded staff roles of a demo hotel, and guests of in-house stays.</summary>
public static class Actors
{
    public const string Reception = "REC";
    public const string FrontOfficeManager = "FDM";
    public const string HousekeepingSupervisor = "HKS";
    public const string Housekeeper = "HK";
    public const string MaintenanceSupervisor = "MTS";
    public const string Technician = "TEC";
    public const string FoodAndBeverageManager = "FBM";
    public const string Kitchen = "KIT";
    public const string Runner = "SRV";

    /// <summary>The <paramref name="number"/>-th in-house guest of the run (1-based), the stay chosen by the seed.</summary>
    public static string Guest(int number) => string.Create(CultureInfo.InvariantCulture, $"G{number}");

    /// <summary>The <paramref name="number"/>-th guest leaving today (1-based), the stay chosen by the seed.</summary>
    public static string Departing(int number) => string.Create(CultureInfo.InvariantCulture, $"D{number}");

    public static bool IsGuest(string actor) =>
        actor is ['G' or 'D', _, ..] && int.TryParse(actor.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out _);
}

/// <summary>
/// What a step works with: the actors' calls, the seeded random source, the run's notes between steps and lookups that
/// always list in the same order (by room number), so the same seed on the same hotel chooses the same rooms.
/// </summary>
public sealed class ScenarioContext(ActorClient actors, int seed, DateTimeOffset startedAt, Guid? demoGuestStay = null)
{
    private readonly Dictionary<string, object> _notes = new(StringComparer.Ordinal);
    /// <summary>How many of today's departures the run keeps for its own guests (<c>D1</c>, <c>D2</c>); reception checks out the rest.</summary>
    public const int DepartingGuests = 2;

    private List<JsonElement>? _staying;
    private List<JsonElement>? _departing;

    public Random Random { get; } = new(seed);

    /// <summary>The scenario's start (virtual time of the tenant).</summary>
    public DateTimeOffset StartedAt => startedAt;

    public ActorClient Actors => actors;

    public void Note(string key, object value) => _notes[key] = value;

    public T? Noted<T>(string key) => _notes.TryGetValue(key, out var value) && value is T typed ? typed : default;

    public Task<SimulationResponse> GetAsync(string actor, string path, CancellationToken cancellationToken) =>
        actors.SendAsync(actor, HttpMethod.Get, path, null, null, cancellationToken);

    public Task<SimulationResponse> PostAsync(string actor, string path, object? body, string? stepKey, CancellationToken cancellationToken) =>
        actors.SendAsync(actor, HttpMethod.Post, path, body, stepKey, cancellationToken);

    public Task<SimulationResponse> PutAsync(string actor, string path, object? body, CancellationToken cancellationToken) =>
        actors.SendAsync(actor, HttpMethod.Put, path, body, null, cancellationToken);

    /// <summary>The hotel's business date (reception's view).</summary>
    public async Task<DateOnly> BusinessDateAsync(CancellationToken cancellationToken)
    {
        var day = await GetAsync(DaySimulator.Actors.Reception, "/api/business-day", cancellationToken).ConfigureAwait(false);
        return DateOnly.Parse(day.Body.GetProperty("date").GetString()!, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Stays in house now that the simulator may act on, by room number: every one but the demo guest's
    /// (<see cref="DemoGuestStays"/>, pinned when the run started) — no step can check it out, move it or act as its guest.
    /// </summary>
    public async Task<IReadOnlyList<JsonElement>> InHouseAsync(CancellationToken cancellationToken)
    {
        var stays = await GetAsync(DaySimulator.Actors.Reception, "/api/stays", cancellationToken).ConfigureAwait(false);
        return stays.IsSuccess
            ? [.. stays.Body.EnumerateArray().Where(stay => stay.GetProperty("id").GetGuid() != demoGuestStay).OrderBy(RoomNumber, StringComparer.Ordinal)]
            : [];
    }

    /// <summary>
    /// The stay of a guest actor, chosen once per run by the seed, by room number: <c>G</c> guests from the stays in
    /// house beyond today, <c>D</c> guests from those leaving today — never the demo guest's stay.
    /// </summary>
    public async Task<JsonElement?> GuestStayAsync(string actor, CancellationToken cancellationToken)
    {
        if (_staying is null || _departing is null)
        {
            var today = await BusinessDateAsync(cancellationToken).ConfigureAwait(false);
            var stays = (await InHouseAsync(cancellationToken).ConfigureAwait(false)).ToList();
            _staying = Choose([.. stays.Where(stay => Departure(stay) > today)], 6);
            _departing = Choose([.. stays.Where(stay => Departure(stay) == today)], DepartingGuests);
        }

        var pool = actor.StartsWith('D') ? _departing : _staying;
        var number = int.Parse(actor.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
        return number >= 1 && number <= pool.Count ? pool[number - 1] : null;
    }

    /// <summary>The room of a guest actor ("—" when the hotel has no such guest).</summary>
    public async Task<string> GuestRoomAsync(string actor, CancellationToken cancellationToken) =>
        await GuestStayAsync(actor, cancellationToken).ConfigureAwait(false) is { } stay ? RoomNumber(stay) : "—";

    private List<JsonElement> Choose(List<JsonElement> candidates, int count)
    {
        var chosen = new List<JsonElement>();
        while (candidates.Count > 0 && chosen.Count < count)
        {
            var index = Random.Next(candidates.Count);
            chosen.Add(candidates[index]);
            candidates.RemoveAt(index);
        }

        return chosen;
    }

    private static DateOnly Departure(JsonElement stay) =>
        DateOnly.Parse(stay.GetProperty("expectedDeparture").GetString()!, CultureInfo.InvariantCulture);

    /// <summary>Polls <paramref name="find"/> until it answers (effects of events arrive within seconds); <see langword="null"/> after 20 s.</summary>
    public static async Task<JsonElement?> EventuallyAsync(Func<Task<JsonElement?>> find, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(find);
        var waited = System.Diagnostics.Stopwatch.StartNew(); // real waiting, not a business instant
        while (true)
        {
            if (await find().ConfigureAwait(false) is { } found)
            {
                return found;
            }

            if (waited.Elapsed > TimeSpan.FromSeconds(20))
            {
                return null;
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
    }

    public static string RoomNumber(JsonElement element) =>
        element.TryGetProperty("roomNumber", out var room) && room.ValueKind == JsonValueKind.String ? room.GetString()! : string.Empty;

    /// <summary>"201", or "409 dining.order_not_open": the status and the error code, as a step outcome.</summary>
    public static string Outcome(SimulationResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var status = ((int)response.Status).ToString(CultureInfo.InvariantCulture);
        return response.ErrorCode is { } code ? $"{status} {code}" : status;
    }
}
