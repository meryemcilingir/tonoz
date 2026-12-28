using System.Globalization;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Text;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Features.Common;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Reservations.Features.Rates;

/// <summary>The CSV columns of nightly rates (task 5.9): rate plan code, room type code, date (yyyy-MM-dd), amount (0.00), currency.</summary>
internal static class RateCsv
{
    public static readonly string[] Header = ["ratePlan", "roomType", "date", "amount", "currency"];
    public const int MaxDays = 731;
}

/// <summary>The base plans' nightly rates of <c>[from, to]</c> (default: the next 30 days) as CSV.</summary>
internal sealed record ExportRates(DateOnly? From, DateOnly? To) : IQuery<Result<string>>;

internal sealed class ExportRatesHandler(ReservationsDbContext db, ITenantContext tenant, IPropertySetupApi setup, IClock clock) : IQueryHandler<ExportRates, Result<string>>
{
    public static readonly Error InvalidRange = Error.Validation("reservations.invalid_range", "Choose up to two years, the end not before the start.");

    public async Task<Result<string>> HandleAsync(ExportRates request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await PropertyScope.LoadAsync(tenant, setup, clock, cancellationToken, db);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var (_, propertyId, _, today) = scope.Value;
        var from = request.From ?? today;
        var to = request.To ?? from.AddDays(29);
        if (to < from || to.DayNumber - from.DayNumber >= RateCsv.MaxDays)
        {
            return InvalidRange;
        }

        var plans = await db.RatePlans.AsNoTracking().Where(plan => plan.PropertyId == propertyId).ToDictionaryAsync(plan => plan.Id, plan => plan.Code, cancellationToken);
        var types = (await setup.GetRoomTypesAsync(propertyId, cancellationToken)).ToDictionary(type => type.Id, type => type.Code);
        var rates = await db.DailyRates.AsNoTracking()
            .Where(rate => rate.PropertyId == propertyId && rate.Date >= from && rate.Date <= to)
            .ToListAsync(cancellationToken);
        return Csv.Write(
        [
            RateCsv.Header,
            .. rates
                .OrderBy(rate => plans.GetValueOrDefault(rate.RatePlanId), StringComparer.Ordinal)
                .ThenBy(rate => types.GetValueOrDefault(rate.RoomTypeId), StringComparer.Ordinal)
                .ThenBy(rate => rate.Date)
                .Select(rate => (IReadOnlyList<string?>)
                [
                    plans.GetValueOrDefault(rate.RatePlanId), types.GetValueOrDefault(rate.RoomTypeId), rate.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    rate.Amount.Amount.ToString("0.00", CultureInfo.InvariantCulture), rate.Amount.Currency,
                ]),
        ]);
    }
}

/// <summary>
/// Task 5.9: nightly rates from CSV — each row checked first (a base plan of the property, a room type, a date from today,
/// an amount above zero in the property's currency, no row twice); with any problem nothing is written. <c>DryRun</c> only
/// checks. Writes like the rate grid (an upsert per plan, room type and date).
/// </summary>
internal sealed record ImportRates(string Csv, bool DryRun) : ICommand<Result<CsvImportReport>>;

internal sealed class ImportRatesHandler(ReservationsDbContext db, ITenantContext tenant, IPropertySetupApi setup, IClock clock) : ICommandHandler<ImportRates, Result<CsvImportReport>>
{
    /// <summary>A file that is no CSV with the expected columns: a report with that one problem, nothing written.</summary>
    private static CsvImportReport Unreadable(bool dryRun) => new(0, 0, 0, dryRun, [new CsvRowError(1, null, "unreadable", "The file is not a CSV file with the expected columns.")]);

    public async Task<Result<CsvImportReport>> HandleAsync(ImportRates request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await PropertyScope.LoadAsync(tenant, setup, clock, cancellationToken, db);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var (tenantId, propertyId, settings, today) = scope.Value;
        IReadOnlyList<IReadOnlyList<string>> rows;
        try
        {
            rows = Csv.Parse(request.Csv);
        }
        catch (FormatException)
        {
            return Unreadable(request.DryRun);
        }

        if (rows.Count == 0 || !rows[0].Take(4).Select(cell => cell.Trim()).SequenceEqual(RateCsv.Header.Take(4), StringComparer.OrdinalIgnoreCase) || rows.Count - 1 > Csv.MaxRows)
        {
            return Unreadable(request.DryRun);
        }

        var plans = await db.RatePlans.AsNoTracking().Where(plan => plan.PropertyId == propertyId).ToListAsync(cancellationToken);
        var types = await setup.GetRoomTypesAsync(propertyId, cancellationToken);
        var errors = new List<CsvRowError>();
        var valid = new List<(Guid Plan, Guid Type, DateOnly Date, decimal Amount)>();
        var seen = new HashSet<(Guid, Guid, DateOnly)>();
        for (var index = 1; index < rows.Count; index++)
        {
            var line = index + 1;
            var cells = rows[index];
            string Cell(int column) => column < cells.Count ? cells[column].Trim() : string.Empty;
            if (cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var before = errors.Count;
            var plan = plans.FirstOrDefault(candidate => string.Equals(candidate.Code, Cell(0), StringComparison.OrdinalIgnoreCase));
            if (plan is null)
            {
                errors.Add(new CsvRowError(line, "ratePlan", "unknown_rate_plan", "No rate plan with this code."));
            }
            else if (plan.IsDerived)
            {
                errors.Add(new CsvRowError(line, "ratePlan", "derived_rate_plan", "This plan's prices follow its base plan; import the base plan."));
            }

            var type = types.FirstOrDefault(candidate => string.Equals(candidate.Code, Cell(1), StringComparison.OrdinalIgnoreCase));
            if (type is null)
            {
                errors.Add(new CsvRowError(line, "roomType", "unknown_room_type", "No room type with this code."));
            }

            if (!DateOnly.TryParseExact(Cell(2), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                errors.Add(new CsvRowError(line, "date", "invalid_date", "Use the form 2027-01-31."));
            }
            else if (date < today || date.DayNumber - today.DayNumber >= RateCsv.MaxDays)
            {
                errors.Add(new CsvRowError(line, "date", "date_out_of_range", "Only dates from today and up to two years ahead."));
            }

            if (!decimal.TryParse(Cell(3), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0 || decimal.Round(amount, 4) != amount || amount > 1_000_000m)
            {
                errors.Add(new CsvRowError(line, "amount", "invalid_amount", "An amount above zero, like 120.00."));
            }

            if (Cell(4) is { Length: > 0 } currency && !string.Equals(currency, settings.Currency, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(new CsvRowError(line, "currency", "wrong_currency", $"Prices are in {settings.Currency}."));
            }

            if (errors.Count == before && !seen.Add((plan!.Id.Value, type!.Id.Value, date)))
            {
                errors.Add(new CsvRowError(line, null, "duplicate", "The same plan, room type and date appear twice."));
            }

            if (errors.Count == before)
            {
                valid.Add((plan!.Id.Value, type!.Id.Value, date, amount));
            }
        }

        var total = valid.Count + errors.Select(error => error.Line).Distinct().Count();
        if (request.DryRun || errors.Count > 0)
        {
            return new CsvImportReport(total, valid.Count, 0, request.DryRun, errors);
        }

        var written = 0;
        foreach (var (plan, type, date, amount) in valid)
        {
            written += await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO reservations.daily_rates (tenant_id, rate_plan_id, room_type_id, date, property_id, amount, currency)
                VALUES ({tenantId.Value}, {plan}, {type}, {date}, {propertyId.Value}, {amount}, {settings.Currency})
                ON CONFLICT (tenant_id, rate_plan_id, room_type_id, date)
                DO UPDATE SET amount = EXCLUDED.amount, currency = EXCLUDED.currency
                """,
                cancellationToken);
        }

        return new CsvImportReport(total, valid.Count, written, DryRun: false, errors);
    }
}

internal static class RateCsvEndpoints
{
    /// <summary><c>GET /api/rate-plans/daily-rates/export?from=&amp;to=</c> (text/csv), <c>POST /api/rate-plans/daily-rates/import?dryRun=</c> — <c>rates.manage</c>.</summary>
    public static void Map(IEndpointRouteBuilder plans)
    {
        plans.MapGet(
                "/daily-rates/export",
                async (DateOnly? from, DateOnly? to, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                {
                    var csv = await dispatcher.QueryAsync(new ExportRates(from, to), cancellationToken);
                    return csv.IsSuccess ? Results.Text(csv.Value, "text/csv; charset=utf-8") : csv.Error.ToProblem();
                })
            .WithName("ExportRates")
            .Produces<string>(StatusCodes.Status200OK, "text/csv")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Rates.Manage);

        plans.MapPost(
                "/daily-rates/import",
                async (bool? dryRun, CsvImportBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ImportRates(body.Csv, dryRun ?? true), cancellationToken)).ToHttpResult())
            .WithName("ImportRates")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.Rates.Manage);
    }
}
