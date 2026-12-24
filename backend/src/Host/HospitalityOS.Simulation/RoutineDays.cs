using System.Globalization;
using System.Text.Json;
using HospitalityOS.Simulation.DemoTemplate;
using Microsoft.Extensions.Logging;

namespace HospitalityOS.Simulation;

/// <summary>
/// An ordinary hotel day without a script: check-outs of the day, a few new bookings from a deterministic generator,
/// cleaning and inspection, check-ins (a room is suggested where none is assigned) and the night audit. Used to roll a
/// demo hotel forward to today and to give Harbor City Hotel its short history.
/// </summary>
public sealed partial class RoutineDays(HotelOperations operations, IReadOnlyList<(string First, string Last)> names, ILogger logger)
{
    /// <summary>Plays <paramref name="day"/> completely, night audit included.</summary>
    public async Task PlayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await MorningAsync(day, cancellationToken);
        await AfternoonAsync(day, cancellationToken);
        operations.At(day, new TimeOnly(23, 30));
        await operations.NightAuditAsync($"night-audit/{day:yyyyMMdd}", cancellationToken);
    }

    /// <summary>
    /// Check-outs, new bookings and cleaning of <paramref name="day"/>, up to 10:00. <paramref name="time"/> maps the
    /// planned local times (07:30, 09:00, 10:00) onto others, e.g. into the part of today already past.
    /// <paramref name="keyTag"/> keeps the bookings' idempotency keys apart from a later full replay of the same day
    /// (a hotel seeded up to this morning plays the whole day when it is rolled forward).
    /// </summary>
    public async Task MorningAsync(DateOnly day, CancellationToken cancellationToken, Func<TimeOnly, TimeOnly>? time = null, string keyTag = "")
    {
        time ??= planned => planned;
        LogDay(logger, operations.Hotel.Key, day);
        operations.At(day, time(new TimeOnly(7, 30)));
        foreach (var stay in await operations.InHouseAsync(null, cancellationToken))
        {
            if (Date(stay, "expectedDeparture") <= day)
            {
                await operations.CheckOutAsync(stay.GetProperty("id").GetGuid(), $"check-out/{stay.GetProperty("id").GetGuid()}", cancellationToken);
            }
        }

        operations.At(day, time(new TimeOnly(9, 0)));
        await GeneratedBookingsAsync(day, keyTag, cancellationToken);

        operations.At(day, time(new TimeOnly(10, 0)));
        await operations.SettleAsync(cancellationToken);
        await operations.HousekeepingAsync(_ => CleaningTarget.Inspected, cancellationToken);
    }

    /// <summary>The arrivals of <paramref name="day"/> check in from 14:00.</summary>
    public async Task AfternoonAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var time = new TimeOnly(14, 0);
        foreach (var reservation in await operations.ArrivalsAsync(day, cancellationToken))
        {
            var id = reservation.GetProperty("id").GetGuid();
            foreach (var line in reservation.GetProperty("lines").EnumerateArray())
            {
                operations.At(day, time);
                time = time.AddMinutes(9);
                var hasRoom = line.GetProperty("rooms").GetArrayLength() > 0;
                await operations.ArriveAsync(id, line.GetProperty("id").GetGuid(), hasRoom, $"check-in/{id}/{line.GetProperty("id").GetGuid()}", cancellationToken);
            }
        }
    }

    /// <summary>
    /// A few new bookings a day for the next two weeks, in room types that still have rooms (deterministic per hotel and
    /// date). The first arrives the same day for two nights or more, so a young hotel fills up within its first days and
    /// always has a guest in house.
    /// </summary>
    private async Task GeneratedBookingsAsync(DateOnly day, string keyTag, CancellationToken cancellationToken)
    {
        var random = new Random(day.DayNumber ^ StableHash(operations.Hotel.Key + keyTag));
        var count = random.Next(2, 6);
        for (var number = 0; number < count; number++)
        {
            // The first booking of each day arrives that day for at least two nights, so the hotel always has guests
            // in house the next morning; without it some dates' seeds booked only future arrivals and left a young hotel
            // (Harbor's seven days of history) empty on the day it is frozen.
            var arrival = number == 0 ? day : day.AddDays(random.Next(0, 12));
            var departure = arrival.AddDays(number == 0 ? random.Next(2, 5) : random.Next(1, 5));
            var types = await operations.AvailableTypesAsync(arrival, departure, 2, cancellationToken);
            if (types.Count == 0)
            {
                continue;
            }

            var type = types[random.Next(types.Count)];
            var booking = new PlannedReservation(
                number, type, null, day, arrival, departure, names[random.Next(names.Count)].First, names[random.Next(names.Count)].Last,
                "en", 0, "Ota", operations.Hotel.BestAvailableRate, 1, 0, null, AssignAtBooking: false, AssignOnArrivalDay: false, CancelOn: null);
            await operations.BookAsync(booking, $"generated{keyTag}/{day:yyyyMMdd}/{number}", cancellationToken);
        }
    }

    /// <summary>A hash that does not change between processes (string.GetHashCode does).</summary>
    private static int StableHash(string value) => value.Aggregate(17, (hash, character) => unchecked((hash * 31) + character));

    private static DateOnly Date(JsonElement element, string property) => DateOnly.Parse(element.GetProperty(property).GetString()!, CultureInfo.InvariantCulture);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo hotel {Hotel}: playing {Day}")]
    private static partial void LogDay(ILogger logger, string hotel, DateOnly day);
}
