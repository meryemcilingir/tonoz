using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// A confirmed one-night reservation written with raw SQL as <c>hos_app</c> in a tenant transaction — for tests that need
/// another tenant's reservation (isolation suite) without going through booking.
/// </summary>
/// <summary>A seeded reservation and its single line.</summary>
public sealed record SeededReservation(Guid Id, Guid LineId);

public static class ReservationSeed
{
    public static async Task<SeededReservation> SeedReservationAsync(this PostgresFixture database, SeededHotel hotel, SeededRates rates, DateOnly arrival, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        ArgumentNullException.ThrowIfNull(rates);
        var reservationId = Guid.CreateVersion7();
        var lineId = Guid.CreateVersion7();

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO reservations.reservations (id, tenant_id, property_id, confirmation_number, status, arrival, departure, source,
                booker_first_name, booker_last_name, booker_email, booker_phone, booker_language, booker_vip_level, booker_guest_id,
                notes, currency, created_at, updated_at, created_by)
            VALUES (@id, @tenant_id, @property_id, upper(substr(md5(@id::text), 1, 8)), 'Confirmed', @arrival, @arrival + 1, 'Direct',
                'Seeded', 'Guest', 'seeded.guest@example.test', NULL, 'en', 0, NULL, NULL, @currency, @now, @now, NULL);
            INSERT INTO reservations.reservation_lines (id, tenant_id, reservation_id, room_type_id, rate_plan_id, rate_plan_code, rate_plan_name,
                meal_plan, adults, children, policy_code, policy_name, policy_free_until_hours_before_arrival, policy_penalty_type, policy_penalty_value)
            VALUES (@line, @tenant_id, @id, @room_type, @plan, 'BAR', 'Best available rate', 'RoomOnly', 2, 0, 'FLEX', 'Flexible', 48, 'FirstNight', 0);
            INSERT INTO reservations.reservation_nights (tenant_id, line_id, date, amount, currency)
            VALUES (@tenant_id, @line, @arrival, 100, @currency);
            """,
            cancellationToken,
            ("id", reservationId),
            ("line", lineId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value),
            ("arrival", arrival),
            ("currency", hotel.Currency),
            ("room_type", hotel.RoomTypes[0].Id),
            ("plan", rates.BasePlanId));
        await transaction.CommitAsync(cancellationToken);
        return new SeededReservation(reservationId, lineId);
    }

    /// <summary>An in-house stay for a seeded reservation (raw SQL as <c>hos_app</c>), for tests needing another tenant's stay.</summary>
    public static async Task<Guid> SeedStayAsync(this PostgresFixture database, SeededHotel hotel, SeededReservation reservation, DateOnly arrival, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        ArgumentNullException.ThrowIfNull(reservation);
        var stayId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO frontdesk.stays (id, tenant_id, property_id, reservation_id, line_id, current_room_id, status, arrival, expected_departure,
                checked_in_at, checked_in_by, checked_out_at, departed_on, is_walk_in, vip)
            VALUES (@id, @tenant_id, @property_id, @reservation, @line, @room, 'InHouse', @arrival, @arrival + 1, @now, NULL, NULL, NULL, false, false)
            """,
            cancellationToken,
            ("id", stayId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value),
            ("reservation", reservation.Id),
            ("line", reservation.LineId),
            ("room", hotel.RoomTypes[0].RoomIds[0]),
            ("arrival", arrival));
        await transaction.CommitAsync(cancellationToken);
        return stayId;
    }

    /// <summary>
    /// A guest access token (check-in QR, ADR-0022) for a seeded in-house stay (raw SQL as <c>hos_app</c>): returns the row
    /// id and the secret, which is stored only as its SHA-256.
    /// </summary>
    public static async Task<(Guid TokenId, string Secret)> SeedGuestAccessTokenAsync(this PostgresFixture database, SeededHotel hotel, Guid stayId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var tokenId = Guid.CreateVersion7();
        var secret = HospitalityOS.BuildingBlocks.Security.GuestSecret.New(HospitalityOS.BuildingBlocks.Security.GuestSecret.AccessTokenBytes);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO frontdesk.guest_access_tokens (id, tenant_id, property_id, stay_id, token_hash, channel, issued_at, expires_at, issued_by, revoked_at, revocation_reason)
            VALUES (@id, @tenant_id, @property_id, @stay, @hash, 'CheckInQr', @now, @now + interval '30 days', NULL, NULL, NULL)
            """,
            cancellationToken,
            ("id", tokenId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value),
            ("stay", stayId),
            ("hash", HospitalityOS.BuildingBlocks.Security.GuestSecret.Hash(secret)));
        await transaction.CommitAsync(cancellationToken);
        return (tokenId, secret);
    }

    /// <summary>An open folio with one charge for a seeded stay (raw SQL as <c>hos_app</c>); returns (folio, entry).</summary>
    public static async Task<(Guid FolioId, Guid EntryId)> SeedFolioAsync(this PostgresFixture database, SeededHotel hotel, Guid stayId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var folioId = Guid.CreateVersion7();
        var entryId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO billing.folios (id, tenant_id, property_id, stay_id, status, currency, balance, opened_at, closed_at)
            VALUES (@folio, @tenant_id, @property_id, @stay, 'Open', @currency, 40, @now, NULL);
            INSERT INTO billing.folio_entries (id, tenant_id, property_id, folio_id, type, amount, currency, description, category, source_type, source_id,
                business_date, reverses_entry_id, reversed_type, payment_method, payment_reference, posted_by, posted_at)
            VALUES (@entry, @tenant_id, @property_id, @folio, 'Charge', 40, @currency, 'Minibar', 'FoodAndBeverage', NULL, NULL, @today, NULL, NULL, NULL, NULL, NULL, @now);
            """,
            cancellationToken,
            ("folio", folioId),
            ("entry", entryId),
            ("today", RateSeed.LocalToday(hotel.TimeZoneId)),
            ("stay", stayId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value),
            ("currency", hotel.Currency));
        await transaction.CommitAsync(cancellationToken);
        return (folioId, entryId);
    }

    /// <summary>A completed night audit run with its five steps (raw SQL as <c>hos_app</c>), for tests needing another tenant's run.</summary>
    public static async Task<Guid> SeedNightAuditAsync(this PostgresFixture database, SeededHotel hotel, DateOnly businessDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var runId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO frontdesk.night_audit_runs (id, tenant_id, property_id, business_date, status, started_by, started_at, completed_at, last_error)
            VALUES (@run, @tenant_id, @property_id, @date, 'Completed', NULL, @now, @now, NULL);
            INSERT INTO frontdesk.night_audit_steps (tenant_id, run_id, number, name, status, result, completed_at)
            SELECT @tenant_id, @run, n, name, 'Completed', 'seeded', @now
            FROM (VALUES (1, 'LockBusinessDay'), (2, 'MarkNoShows'), (3, 'PostRoomCharges'), (4, 'SnapshotDailyFigures'), (5, 'AdvanceBusinessDate')) AS steps(n, name);
            """,
            cancellationToken,
            ("run", runId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value),
            ("date", businessDate));
        await transaction.CommitAsync(cancellationToken);
        return runId;
    }

    /// <summary>A late charge on the stay's folio (task 3.5, B7; raw SQL as <c>hos_app</c>), for tests needing another tenant's.</summary>
    public static async Task<Guid> SeedLateChargeAsync(this PostgresFixture database, SeededHotel hotel, Guid stayId, Guid folioId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var id = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO billing.late_charges (id, tenant_id, property_id, stay_id, folio_id, kind, amount, currency, description, category, source_type, source_id,
                room_number, business_date, recorded_at)
            VALUES (@id, @tenant_id, @property_id, @stay, @folio, 'Charge', 12, @currency, 'Seeded late charge of tenant B', 'FoodAndBeverage', 'DiningOrder', @id::text,
                NULL, @today, @now);
            """,
            cancellationToken,
            ("id", id),
            ("today", RateSeed.LocalToday(hotel.TimeZoneId)),
            ("stay", stayId),
            ("folio", folioId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value),
            ("currency", hotel.Currency));
        await transaction.CommitAsync(cancellationToken);
        return id;
    }
}
