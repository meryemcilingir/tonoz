using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.Modules.Billing.Tests;

/// <summary>Task 1.10: folios (opened from check-in), charges, payments, reversals — B1–B6 and the insert-only ledger.</summary>
public sealed class FolioTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task F2_check_in_opens_exactly_one_folio_for_the_stay()
    {
        var (hotel, folio) = await InHouseFolioAsync();

        Assert.Equal("Open", folio.GetProperty("status").GetString());
        Assert.Equal("0.0000", Amount(folio.GetProperty("balance")));
        Assert.Single(await database.EventsAsync("billing", "billing.folio-opened", hotel.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task B2_balance_is_charges_minus_payments_minus_charge_reversals_plus_payment_reversals()
    {
        var (hotel, folio) = await InHouseFolioAsync();
        var id = Id(folio);

        var charged = await ChargeAsync(hotel.Desk, id, "120.00");
        var paid = await PayAsync(hotel.Desk, id, "50");
        var chargeReversed = await ReverseAsync(hotel.Desk, id, EntryId(charged, "Charge"), "20");
        var paymentReversed = await ReverseAsync(hotel.Desk, id, EntryId(paid, "Payment"), null);

        Assert.Equal("120.0000", Amount(charged.Body.GetProperty("balance")));
        Assert.Equal("70.0000", Amount(paid.Body.GetProperty("balance")));
        Assert.Equal("50.0000", Amount(chargeReversed.Body.GetProperty("balance")));
        Assert.Equal("100.0000", Amount(paymentReversed.Body.GetProperty("balance")));
        var derived = await SqlHelpers.ScalarAsync<decimal>(
            database.SuperuserConnectionString,
            """
            SELECT sum(CASE WHEN type = 'Charge' THEN amount WHEN type = 'Payment' THEN -amount
                            WHEN reversed_type = 'Payment' THEN amount ELSE -amount END)
            FROM billing.folio_entries WHERE folio_id = @f
            """,
            Token,
            ("f", id));
        Assert.Equal(100m, derived); // B2: always derivable from the entries
    }

    [Fact]
    public async Task B1_an_entry_is_reversed_once_by_at_most_its_amount_and_reversals_are_final()
    {
        var (hotel, folio) = await InHouseFolioAsync();
        var id = Id(folio);
        var charged = await ChargeAsync(hotel.Desk, id, "80");
        var charge = EntryId(charged, "Charge");

        var tooMuch = await ReverseAsync(hotel.Desk, id, charge, "80.01");
        var reversed = await ReverseAsync(hotel.Desk, id, charge, "30");
        var again = await ReverseAsync(hotel.Desk, id, charge, "10");
        var ofReversal = await ReverseAsync(hotel.Desk, id, EntryId(reversed, "Reversal"), null);

        Assert.Equal("billing.reversal_not_allowed", tooMuch.Code);
        Assert.Equal(HttpStatusCode.OK, reversed.Status);
        Assert.Equal("billing.already_reversed", again.Code);
        Assert.Equal("billing.reversal_not_allowed", ofReversal.Code);
    }

    [Theory]
    [InlineData("UPDATE billing.folio_entries SET description = 'edited'")]
    [InlineData("DELETE FROM billing.folio_entries")]
    public async Task B1_the_application_role_cannot_update_or_delete_folio_entries(string sql)
    {
        var (hotel, folio) = await InHouseFolioAsync();
        await ChargeAsync(hotel.Desk, Id(folio), "10");

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(sql, transaction, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task B3_a_source_posts_once_the_database_refuses_a_second_entry()
    {
        var (hotel, folio) = await InHouseFolioAsync();

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        const string Insert = """
            INSERT INTO billing.folio_entries (id, tenant_id, property_id, folio_id, type, amount, currency, description, category, source_type, source_id,
                business_date, reverses_entry_id, reversed_type, payment_method, payment_reference, posted_by, posted_at)
            VALUES (gen_random_uuid(), @t, @p, @f, 'Charge', 100, 'EUR', 'Room', 'Room', 'RoomCharge', 'stay-x:2026-12-13', @today, NULL, NULL, NULL, NULL, NULL, @now)
            """;
        async Task InsertAsync()
        {
            await using var transaction = await connection.BeginTransactionAsync(Token);
            await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
            await using var command = new NpgsqlCommand(Insert, connection, transaction);
            command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
            command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
            command.Parameters.AddWithValue("f", Id(folio));
            command.Parameters.AddWithValue("today", hotel.Today);
            command.BindRunClock();
            await command.ExecuteNonQueryAsync(Token);
            await transaction.CommitAsync(Token);
        }

        await InsertAsync();
        var exception = await Assert.ThrowsAsync<PostgresException>(InsertAsync);

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
    }

    [Fact]
    public async Task B4_amounts_in_another_currency_are_refused()
    {
        var (hotel, folio) = await InHouseFolioAsync();

        var response = await hotel.Desk.PostJsonAsync($"/api/folios/{Id(folio)}/charges", new { amount = new { amount = "10", currency = "USD" }, description = "Minibar", category = "FoodAndBeverage" }, Token, Key());

        Assert.Equal("billing.currency_mismatch", response.Code);
    }

    [Fact]
    public async Task B6_a_receptionist_reverses_up_to_the_limit_above_it_a_manager_is_needed()
    {
        var (hotel, folio) = await InHouseFolioAsync(); // seeded reversal limit: 100 EUR
        var id = Id(folio);
        var small = await ChargeAsync(hotel.Desk, id, "60");
        var large = await ChargeAsync(hotel.Desk, id, "150");
        using var manager = await database.SignInAsync(hotel.Hotel.Tenant, "FDM", Token);

        var withinLimit = await ReverseAsync(hotel.Desk, id, EntryId(small, "Charge"), null);
        var aboveLimit = await ReverseAsync(hotel.Desk, id, EntryId(large, "Charge", last: true), null);
        var byManager = await ReverseAsync(manager, id, EntryId(large, "Charge", last: true), null);

        Assert.Equal(HttpStatusCode.OK, withinLimit.Status);
        Assert.Equal(HttpStatusCode.Forbidden, aboveLimit.Status);
        Assert.Equal("billing.reversal_above_limit", aboveLimit.Code);
        Assert.Equal(HttpStatusCode.OK, byManager.Status);
        var reversals = await database.EventsAsync("billing", "billing.entry-reversed", hotel.Hotel.Tenant.TenantId, Token);
        Assert.Equal([false, true], reversals.Select(item => item.GetProperty("aboveLimit").GetBoolean()));
    }

    [Fact]
    public async Task E5_a_charge_with_the_same_key_is_posted_once()
    {
        var (hotel, folio) = await InHouseFolioAsync();
        var key = Key();
        var body = new { amount = new { amount = "25", currency = "EUR" }, description = "Laundry", category = "Service" };

        await hotel.Desk.PostJsonAsync($"/api/folios/{Id(folio)}/charges", body, Token, key);
        var replay = await hotel.Desk.PostJsonAsync($"/api/folios/{Id(folio)}/charges", body, Token, key);

        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal("25.0000", Amount(replay.Body.GetProperty("balance")));
        Assert.Single(replay.Body.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task Housekeeping_supervisor_may_not_see_folios()
    {
        var (hotel, folio) = await InHouseFolioAsync();
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);

        var response = await supervisor.GetJsonAsync($"/api/folios/{Id(folio)}", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.Status);
    }

    private async Task<(StayHotel Hotel, JsonElement Folio)> InHouseFolioAsync()
    {
        var hotel = await database.StayHotelAsync(Token);
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], cancellationToken: Token);
        var stay = await hotel.CheckInAsync(booking, cancellationToken: Token);
        var stayId = stay.Body.GetProperty("id").GetGuid();
        var folio = await Eventually.UntilAsync(() => hotel.Desk.GetJsonAsync($"/api/folios?stayId={stayId}", Token), response => response.Status == HttpStatusCode.OK, Token);
        Assert.True(folio.Status == HttpStatusCode.OK, folio.ToString());
        return (hotel, folio.Body);
    }

    private static Guid Id(JsonElement folio) => folio.GetProperty("id").GetGuid();

    private static string Amount(JsonElement money) => money.GetProperty("amount").GetString()!;

    private static string Key() => Guid.NewGuid().ToString("N");

    private static Guid EntryId(ApiResponse response, string type, bool last = false)
    {
        var entries = response.Body.GetProperty("entries").EnumerateArray().Where(entry => entry.GetProperty("type").GetString() == type).ToList();
        return (last ? entries[^1] : entries[0]).GetProperty("id").GetGuid();
    }

    private static Task<ApiResponse> ChargeAsync(HttpClient client, Guid folio, string amount) =>
        client.PostJsonAsync($"/api/folios/{folio}/charges", new { amount = new { amount, currency = "EUR" }, description = "Minibar", category = "FoodAndBeverage" }, Token, Key());

    private static Task<ApiResponse> PayAsync(HttpClient client, Guid folio, string amount) =>
        client.PostJsonAsync($"/api/folios/{folio}/payments", new { amount = new { amount, currency = "EUR" }, method = "Card", reference = "POS 4711" }, Token, Key());

    private static Task<ApiResponse> ReverseAsync(HttpClient client, Guid folio, Guid entry, string? amount) =>
        client.PostJsonAsync(
            $"/api/folios/{folio}/entries/{entry}/reversal",
            new { amount = amount is null ? null : new { amount, currency = "EUR" }, reason = "Correction" },
            Token,
            Key());
}
