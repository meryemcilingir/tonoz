using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>Seeded rates of a hotel: a flexible policy, the base plan (BAR) and a derived plan (percent off).</summary>
public sealed record SeededRates(Guid PolicyId, Guid BasePlanId, Guid DerivedPlanId, decimal PercentOff);

/// <summary>
/// Seeds Reservations rates with raw SQL as <c>hos_app</c> in a tenant transaction (RLS <c>WITH CHECK</c> applies):
/// policy <c>FLEX</c>, base plan <c>BAR</c> with one price per room type for <c>[from, to]</c>, derived plan <c>NRF</c>.
/// </summary>
public static class RateSeed
{
    /// <summary>The run's "today" in the hotel's time zone (<see cref="TestClock"/>), the same day the API sees.</summary>
    public static DateOnly LocalToday(string timeZoneId = "Europe/Istanbul") => TestClock.LocalToday(timeZoneId);

    public static async Task<SeededRates> SeedRatesAsync(
        this PostgresFixture database,
        SeededHotel hotel,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken,
        decimal baseAmount = 100m,
        decimal percentOff = 15m)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var rates = new SeededRates(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), percentOff);
        var tenant = hotel.Tenant;

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO reservations.cancellation_policies (id, tenant_id, property_id, code, name, free_until_hours_before_arrival, penalty_type, penalty_value, created_at, updated_at)
            VALUES (@policy, @tenant_id, @property_id, 'FLEX', 'Flexible', 48, 'FirstNight', 0, @now, @now);
            INSERT INTO reservations.rate_plans (id, tenant_id, property_id, code, name, meal_plan, cancellation_policy_id, is_derived,
                                                 parent_rate_plan_id, derivation, derivation_value, is_active, created_at, updated_at)
            VALUES (@base, @tenant_id, @property_id, 'BAR', 'Best available rate', 'RoomOnly', @policy, false, NULL, NULL, NULL, true, @now, @now),
                   (@derived, @tenant_id, @property_id, 'NRF', 'Non-refundable', 'RoomOnly', @policy, true, @base, 'PercentOff', @percent, true, @now, @now);
            INSERT INTO reservations.daily_rates (tenant_id, rate_plan_id, room_type_id, date, property_id, amount, currency)
            SELECT @tenant_id, @base, room_type_id, day::date, @property_id, @amount, @currency
            FROM unnest(@room_types) AS room_type_id, generate_series(@from::date, @to::date, interval '1 day') AS day;
            """,
            cancellationToken,
            ("policy", rates.PolicyId),
            ("base", rates.BasePlanId),
            ("derived", rates.DerivedPlanId),
            ("percent", percentOff),
            ("tenant_id", tenant.TenantId.Value),
            ("property_id", tenant.PropertyId.Value),
            ("amount", baseAmount),
            ("currency", hotel.Currency),
            ("room_types", hotel.RoomTypes.Select(type => type.Id).ToArray()),
            ("from", from),
            ("to", to));
        await transaction.CommitAsync(cancellationToken);
        return rates;
    }
}
