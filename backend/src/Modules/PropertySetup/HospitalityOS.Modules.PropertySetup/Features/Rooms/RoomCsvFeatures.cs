using System.Text.RegularExpressions;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Text;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Domain.Rooms;
using HospitalityOS.Modules.PropertySetup.Features.Common;
using HospitalityOS.Modules.PropertySetup.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.PropertySetup.Features.Rooms;

/// <summary>The CSV columns of rooms (task 5.9): number, floor (its number), room type (its code), features separated by <c>;</c>, active.</summary>
internal static partial class RoomCsv
{
    public static readonly string[] Header = ["number", "floor", "roomType", "features", "active"];

    [GeneratedRegex("^[A-Za-z0-9-]{1,10}$")]
    public static partial Regex NumberPattern();
}

/// <summary>The property's rooms as CSV, by number (an export a spreadsheet opens; an import reads the same columns).</summary>
internal sealed record ExportRooms : IQuery<Result<string>>;

internal sealed class ExportRoomsHandler(PropertySetupDbContext db, ITenantContext tenant) : IQueryHandler<ExportRooms, Result<string>>
{
    public async Task<Result<string>> HandleAsync(ExportRooms request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var floors = await db.Floors.AsNoTracking().Where(floor => floor.PropertyId == propertyId).ToDictionaryAsync(floor => floor.Id, floor => floor.Number, cancellationToken);
        var types = await db.RoomTypes.AsNoTracking().Where(type => type.PropertyId == propertyId).ToDictionaryAsync(type => type.Id, type => type.Code, cancellationToken);
        var rooms = await db.Rooms.AsNoTracking().Where(room => room.PropertyId == propertyId).OrderBy(room => room.Number).ToListAsync(cancellationToken);
        return Csv.Write(
        [
            RoomCsv.Header,
            .. rooms.Select(room => (IReadOnlyList<string?>)
            [
                room.Number, floors.TryGetValue(room.FloorId, out var floor) ? floor.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
                types.GetValueOrDefault(room.RoomTypeId), string.Join(';', room.Features), room.IsActive ? "true" : "false",
            ]),
        ]);
    }
}

/// <summary>
/// Task 5.9: new rooms from CSV — every row checked first (number pattern, unique in the file and the property, the floor and
/// the room type exist, features); with any problem nothing is written (all or nothing). <c>DryRun</c> only checks. Each
/// created room publishes <c>property.room-changed</c> like a room created on screen. Existing numbers are refused (an
/// import adds rooms, it does not change them).
/// </summary>
internal sealed record ImportRooms(string Csv, bool DryRun) : ICommand<Result<CsvImportReport>>;

internal sealed class ImportRoomsHandler(PropertySetupDbContext db, ITenantContext tenant, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<ImportRooms, Result<CsvImportReport>>
{
    /// <summary>A file that is no CSV with the expected columns: a report with that one problem, nothing written.</summary>
    private static CsvImportReport Unreadable(bool dryRun) => new(0, 0, 0, dryRun, [new CsvRowError(1, null, "unreadable", "The file is not a CSV file with the expected columns.")]);

    public async Task<Result<CsvImportReport>> HandleAsync(ImportRooms request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        IReadOnlyList<IReadOnlyList<string>> rows;
        try
        {
            rows = Csv.Parse(request.Csv);
        }
        catch (FormatException)
        {
            return Unreadable(request.DryRun);
        }

        if (rows.Count == 0 || !rows[0].Take(3).Select(cell => cell.Trim()).SequenceEqual(RoomCsv.Header.Take(3), StringComparer.OrdinalIgnoreCase) || rows.Count - 1 > Csv.MaxRows)
        {
            return Unreadable(request.DryRun);
        }

        var floors = await db.Floors.Where(floor => floor.PropertyId == propertyId).ToListAsync(cancellationToken);
        var types = await db.RoomTypes.Where(type => type.PropertyId == propertyId).ToListAsync(cancellationToken);
        var taken = (await db.Rooms.AsNoTracking().Where(room => room.PropertyId == propertyId).Select(room => room.Number).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var errors = new List<CsvRowError>();
        var valid = new List<(string Number, Domain.Floors.Floor Floor, Domain.RoomTypes.RoomType Type, string[] Features)>();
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
            var number = Cell(0).ToUpperInvariant();
            if (!RoomCsv.NumberPattern().IsMatch(number))
            {
                errors.Add(new CsvRowError(line, "number", "invalid_number", "Use 1–10 letters, digits or '-'."));
            }
            else if (!taken.Add(number))
            {
                errors.Add(new CsvRowError(line, "number", "number_taken", "This room number already exists."));
            }

            var floor = int.TryParse(Cell(1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var floorNumber)
                ? floors.FirstOrDefault(candidate => candidate.Number == floorNumber)
                : null;
            if (floor is null)
            {
                errors.Add(new CsvRowError(line, "floor", "unknown_floor", "No floor with this number."));
            }

            var type = types.FirstOrDefault(candidate => string.Equals(candidate.Code, Cell(2), StringComparison.OrdinalIgnoreCase));
            if (type is null)
            {
                errors.Add(new CsvRowError(line, "roomType", "unknown_room_type", "No room type with this code."));
            }

            var features = Cell(3).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (features.Length > Room.MaxFeatures || features.Any(feature => feature.Length > Room.FeatureMaxLength))
            {
                errors.Add(new CsvRowError(line, "features", "too_many_features", $"At most {Room.MaxFeatures} features of at most {Room.FeatureMaxLength} characters."));
            }

            if (errors.Count == before)
            {
                valid.Add((number, floor!, type!, features));
            }
        }

        var total = valid.Count + errors.Select(error => error.Line).Distinct().Count();
        if (request.DryRun || errors.Count > 0)
        {
            return new CsvImportReport(total, valid.Count, 0, request.DryRun, errors);
        }

        var created = new List<(Room Room, Domain.Floors.Floor Floor)>();
        foreach (var (number, floor, type, features) in valid)
        {
            var room = Room.Create(tenant.RequireTenantId(), propertyId, number, floor.Id, type.Id, features, clock);
            db.Rooms.Add(room);
            created.Add((room, floor));
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var (room, floor) in created)
        {
            await publisher.PublishRoomChangedAsync(room, floor, previousRoomType: null, cancellationToken);
        }

        return new CsvImportReport(total, valid.Count, created.Count, DryRun: false, errors);
    }
}

internal static class RoomCsvEndpoints
{
    /// <summary><c>GET /api/rooms/export</c> (text/csv) and <c>POST /api/rooms/import?dryRun=</c> — <c>property.setup.manage</c>.</summary>
    public static void Map(IEndpointRouteBuilder rooms)
    {
        rooms.MapGet(
                "/export",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                {
                    var csv = await dispatcher.QueryAsync(new ExportRooms(), cancellationToken);
                    return csv.IsSuccess ? Results.Text(csv.Value, "text/csv; charset=utf-8") : csv.Error.ToProblem();
                })
            .WithName("ExportRooms")
            .Produces<string>(StatusCodes.Status200OK, "text/csv")
            .RequirePermission(Permissions.PropertySetup.Manage);

        rooms.MapPost(
                "/import",
                async (bool? dryRun, CsvImportBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ImportRooms(body.Csv, dryRun ?? true), cancellationToken)).ToHttpResult())
            .WithName("ImportRooms")
            .ProducesValidationProblem()
            .RequirePermission(Permissions.PropertySetup.Manage);
    }
}
