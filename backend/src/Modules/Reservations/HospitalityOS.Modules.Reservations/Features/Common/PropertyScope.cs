using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Reservations.Features.Common;

/// <summary>The property a Reservations feature works on: the session's property and its settings.</summary>
internal sealed record PropertyScope(TenantId TenantId, PropertyId PropertyId, PropertySettingsInfo Settings, DateOnly Today)
{
    /// <summary>
    /// The selected property (403 <c>tenant.property_context_missing</c> without one) with its settings (422
    /// <c>reservations.property_not_configured</c> before they exist). <see cref="Today"/> is the business date (see
    /// <see cref="TodayAsync"/>); FrontDesk-initiated operations pass FrontDesk's date instead.
    /// </summary>
    public static async Task<Result<PropertyScope>> LoadAsync(
        ITenantContext tenant,
        IPropertySetupApi setup,
        IClock clock,
        CancellationToken cancellationToken,
        Infrastructure.ReservationsDbContext? db = null)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(clock);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        if (settings is null)
        {
            return ReservationsErrors.PropertyNotConfigured;
        }

        var today = db is null ? settings.LocalDate(clock.UtcNow) : await TodayAsync(db, propertyId, settings, clock, cancellationToken);
        return new PropertyScope(tenant.RequireTenantId(), propertyId, settings, today);
    }

    /// <summary>
    /// The property's "today" for Reservations: the local copy of FrontDesk's business date
    /// (<c>business-day-started</c>, <c>business-date-advanced</c>; Reservations cannot call FrontDesk, modules.md §3), so
    /// between midnight and the night audit the front desk still books, prices and sells last night (owner, 2026-12-29).
    /// The property's local calendar date only while FrontDesk has not opened a business day yet.
    /// </summary>
    public static async Task<DateOnly> TodayAsync(
        Infrastructure.ReservationsDbContext db,
        PropertyId propertyId,
        PropertySettingsInfo settings,
        IClock clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);
        var copy = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            db.BusinessDates.Where(candidate => candidate.PropertyId == propertyId).Select(candidate => (DateOnly?)candidate.Date), cancellationToken);
        return copy ?? settings.LocalDate(clock.UtcNow);
    }
}
