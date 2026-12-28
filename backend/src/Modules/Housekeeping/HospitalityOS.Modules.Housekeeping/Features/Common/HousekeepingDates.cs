using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.Platform.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Features.Common;

/// <summary>Arrival information for the task lists and the cleanliness events (task 2.2).</summary>
internal sealed record ArrivalToday(TimeOnly? ExpectedArrivalTime);

/// <summary>
/// The business date Housekeeping works with — its copy of FrontDesk's, else the property's local date — and the rooms
/// that expect a guest on it (earliest ETA per room).
/// </summary>
internal sealed class HousekeepingDates(HousekeepingDbContext db, IPropertySetupApi setup, IClock clock, IFeatureFlags flags)
{
    /// <summary>Task 5.9: the full H5 order (room type demand, age) — a feature flag, on by default.</summary>
    public Task<bool> SmartOrderAsync(CancellationToken cancellationToken) => flags.IsEnabledAsync(FeatureFlagKeys.HousekeepingSmartOrder, cancellationToken);

    /// <summary>Now, for the age of a task (H5).</summary>
    public DateTimeOffset UtcNow => clock.UtcNow;

    public async Task<DateOnly?> TodayAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var copy = await db.BusinessDates.AsNoTracking().Where(row => row.PropertyId == propertyId).Select(row => (DateOnly?)row.Date).SingleOrDefaultAsync(cancellationToken);
        return copy ?? (await setup.GetSettingsAsync(propertyId, cancellationToken))?.LocalDate(clock.UtcNow);
    }

    /// <summary>Rooms with an arrival segment starting today; the value is the earliest known ETA (null if none).</summary>
    public async Task<IReadOnlyDictionary<RoomId, ArrivalToday>> ArrivalsTodayAsync(PropertyId propertyId, IReadOnlyCollection<RoomId>? rooms, CancellationToken cancellationToken)
    {
        if (await TodayAsync(propertyId, cancellationToken) is not { } today)
        {
            return new Dictionary<RoomId, ArrivalToday>();
        }

        var arrivals = await db.Arrivals.AsNoTracking()
            .Where(arrival => arrival.PropertyId == propertyId && !arrival.CheckedIn && arrival.From == today && (rooms == null || rooms.Contains(arrival.RoomId)))
            .Select(arrival => new { arrival.RoomId, arrival.ExpectedArrivalTime })
            .ToListAsync(cancellationToken);
        return arrivals
            .GroupBy(arrival => arrival.RoomId)
            .ToDictionary(group => group.Key, group => new ArrivalToday(group.Select(arrival => arrival.ExpectedArrivalTime).Where(time => time is not null).Min()));
    }
}
