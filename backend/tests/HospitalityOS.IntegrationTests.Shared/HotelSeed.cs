using HospitalityOS.BuildingBlocks.Tenancy;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>A room type seeded by <see cref="HotelSeed"/> with its rooms.</summary>
public sealed record SeededRoomType(Guid Id, string Code, int MaxOccupancy, IReadOnlyList<Guid> RoomIds);

/// <summary>A property's seeded structure: settings, one floor and the room types with their rooms.</summary>
public sealed record SeededHotel(SeededTenant Tenant, string Currency, string TimeZoneId, Guid FloorId, IReadOnlyList<SeededRoomType> RoomTypes)
{
    public SeededRoomType Type(string code) => RoomTypes.Single(type => type.Code == code);

    /// <summary>The seeded number of a room: 101, 102, … in room type order.</summary>
    public string RoomNumber(Guid roomId) =>
        (101 + RoomTypes.SelectMany(type => type.RoomIds).ToList().IndexOf(roomId)).ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Seeds a property's structure (PropertySetup tables) with raw SQL as <c>hos_app</c> inside a tenant transaction, the
/// same path the application uses (RLS <c>WITH CHECK</c> applies). It publishes no events: tests that need the
/// Reservations inventory create it explicitly. Insights' board rows are written as the structure events would have.
/// </summary>
public static class HotelSeed
{
    public static async Task<SeededHotel> SeedHotelAsync(
        this PostgresFixture database,
        SeededTenant tenant,
        CancellationToken cancellationToken,
        string currency = "EUR",
        string timeZoneId = "Europe/Istanbul",
        params (string Code, int MaxOccupancy, int Rooms)[] roomTypes)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(tenant);
        if (roomTypes.Length == 0)
        {
            roomTypes = [("DBL", 2, 2)];
        }

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", tenant.TenantId.Value));

        await ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO property.property_settings (property_id, tenant_id, time_zone_id, currency, check_in_time, check_out_time,
                default_language, languages, inspection_required, room_charge_allowed, created_at, updated_at,
                reversal_limit_amount, reversal_limit_currency)
            VALUES (@property_id, @tenant_id, @tz, @currency, '14:00', '12:00', 'en', ARRAY['en'], true, true, @now, @now, 100, @currency)
            ON CONFLICT (property_id) DO NOTHING
            """,
            cancellationToken,
            ("property_id", tenant.PropertyId.Value),
            ("tenant_id", tenant.TenantId.Value),
            ("tz", timeZoneId),
            ("currency", currency));

        // Insights knows the time zone as property.settings-changed would have told it (its "today" before a business date).
        await ExecuteAsync(
            connection,
            transaction,
            "INSERT INTO insights.properties (tenant_id, property_id, time_zone_id) VALUES (@tenant_id, @property_id, @tz) ON CONFLICT DO NOTHING",
            cancellationToken,
            ("property_id", tenant.PropertyId.Value),
            ("tenant_id", tenant.TenantId.Value),
            ("tz", timeZoneId));

        var floorId = Guid.CreateVersion7();
        await ExecuteAsync(
            connection,
            transaction,
            "INSERT INTO property.floors (id, tenant_id, property_id, number, name, created_at, updated_at) VALUES (@id, @tenant_id, @property_id, 1, 'First', @now, @now)",
            cancellationToken,
            ("id", floorId),
            ("tenant_id", tenant.TenantId.Value),
            ("property_id", tenant.PropertyId.Value));

        var seeded = new List<SeededRoomType>();
        var roomNumber = 100;
        foreach (var (code, maxOccupancy, rooms) in roomTypes)
        {
            var typeId = Guid.CreateVersion7();
            await ExecuteAsync(
                connection,
                transaction,
                """
                INSERT INTO property.room_types (id, tenant_id, property_id, code, name, base_occupancy, max_occupancy, description, amenities, created_at, updated_at)
                VALUES (@id, @tenant_id, @property_id, @code, @code, 1, @max, NULL, ARRAY[]::text[], @now, @now)
                """,
                cancellationToken,
                ("id", typeId),
                ("tenant_id", tenant.TenantId.Value),
                ("property_id", tenant.PropertyId.Value),
                ("code", code),
                ("max", maxOccupancy));

            // Insights' board knows the type as property.room-type-changed would have told it (task 2.5).
            await ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO insights.board_room_types (tenant_id, room_type_id, property_id, code) VALUES (@tenant_id, @id, @property_id, @code)",
                cancellationToken,
                ("id", typeId),
                ("tenant_id", tenant.TenantId.Value),
                ("property_id", tenant.PropertyId.Value),
                ("code", code));

            var roomIds = new List<Guid>();
            for (var i = 0; i < rooms; i++)
            {
                var roomId = Guid.CreateVersion7();
                roomIds.Add(roomId);
                await ExecuteAsync(
                    connection,
                    transaction,
                    """
                    INSERT INTO property.rooms (id, tenant_id, property_id, number, floor_id, room_type_id, features, static_qr_code_hash, is_active, created_at, updated_at)
                    VALUES (@id, @tenant_id, @property_id, @number, @floor_id, @type_id, ARRAY[]::text[], @qr, true, @now, @now)
                    """,
                    cancellationToken,
                    ("id", roomId),
                    ("tenant_id", tenant.TenantId.Value),
                    ("property_id", tenant.PropertyId.Value),
                    ("number", (++roomNumber).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("floor_id", floorId),
                    ("type_id", typeId),
                    ("qr", System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

                // ... and the room as property.room-changed would have (vacant, cleanliness not reported yet).
                await ExecuteAsync(
                    connection,
                    transaction,
                    """
                    INSERT INTO insights.board_rooms (tenant_id, room_id, property_id, number, floor, room_type_id, is_active, occupancy, stay_id, cleanliness, sequence, updated_at)
                    VALUES (@tenant_id, @id, @property_id, @number, 1, @type_id, true, 'Vacant', NULL, NULL, 0, @now)
                    """,
                    cancellationToken,
                    ("id", roomId),
                    ("tenant_id", tenant.TenantId.Value),
                    ("property_id", tenant.PropertyId.Value),
                    ("number", roomNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("type_id", typeId));
            }

            seeded.Add(new SeededRoomType(typeId, code, maxOccupancy, roomIds));
        }

        await transaction.CommitAsync(cancellationToken);
        return new SeededHotel(tenant, currency, timeZoneId, floorId, seeded);
    }

    internal static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
#pragma warning disable CA2100 // Constant SQL of the test seeds; values are parameters.
        await using var command = new NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.BindRunClock();
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The property's tenant as a seeded pair, for helpers that take a <see cref="TenantId"/>.</summary>
    public static TenantId TenantOf(this SeededHotel hotel) => hotel?.Tenant.TenantId ?? throw new ArgumentNullException(nameof(hotel));
}
