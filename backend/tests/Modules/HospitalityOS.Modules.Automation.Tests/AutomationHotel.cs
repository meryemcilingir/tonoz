using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>A hotel for engine tests: structure (SQL), a general manager who writes the rules and an F&amp;B manager who receives notifications.</summary>
internal sealed record AutomationHotel(PostgresFixture Database, SeededHotel Hotel, HttpClient Manager)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public TenantId TenantId => Hotel.Tenant.TenantId;

    public PropertyId PropertyId => Hotel.Tenant.PropertyId;

    public static async Task<AutomationHotel> CreateAsync(PostgresFixture database, CancellationToken cancellationToken)
    {
        var hotel = await database.SeedHotelAsync(await database.CreateTenantAsync(cancellationToken), cancellationToken);
        var manager = await database.SignInAsync(hotel.Tenant, "GM", cancellationToken);
        await database.CreateStaffAsync(hotel.Tenant, "FBM", cancellationToken);
        return new AutomationHotel(database, hotel, manager);
    }

    /// <summary>Saves a rule through the API as <paramref name="client"/> (default the manager); asserts 201.</summary>
    public async Task<JsonElement> RuleAsync(string name, string trigger, string? conditions, string actions, bool enabled = true, HttpClient? client = null, CancellationToken cancellationToken = default)
    {
        var response = await (client ?? Manager).PostJsonAsync("/api/automations/rules", Body(name, trigger, conditions, actions, enabled), cancellationToken);
        Assert.True(response.Status == HttpStatusCode.Created, response.ToString());
        return response.Body;
    }

    public static object Body(string name, string trigger, string? conditions, string actions, bool enabled, uint? rowVersion = null) => new
    {
        name,
        trigger,
        conditions = conditions is null ? (JsonElement?)null : JsonDocument.Parse(conditions).RootElement.Clone(),
        actions = JsonDocument.Parse(actions).RootElement.Clone(),
        isEnabled = enabled,
        rowVersion,
    };

    /// <summary>
    /// Writes an integration event into <paramref name="schema"/>'s outbox as the publisher would (E1, E4) and wakes the
    /// processor — every consumer of the type receives it. <paramref name="actorType"/> <c>Automation</c> with an execution
    /// id plays an event an automation caused (AU2).
    /// </summary>
    public async Task<Guid> PublishAsync(string schema, string type, object payload, CancellationToken cancellationToken, string actorType = "System", Guid? actorId = null, Guid? id = null)
    {
        var eventId = id ?? Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(Database.SuperuserConnectionString);
        await connection.OpenAsync(cancellationToken);
#pragma warning disable CA2100 // The schema is a test constant; values are parameters.
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO "{schema}".outbox_messages
                (id, tenant_id, property_id, type, schema_version, payload, correlation_id, causation_id, actor_type, actor_id, occurred_at, status, attempts, next_attempt_at)
            VALUES (@id, @tenant, @property, @type, 1, @payload::jsonb, @correlation, NULL, @actor_type, @actor_id, @now, 'Pending', 0, @now);
            SELECT pg_notify('hos_outbox', @schema);
            """,
            connection);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("id", eventId);
        command.Parameters.AddWithValue("tenant", TenantId.Value);
        command.Parameters.AddWithValue("property", PropertyId.Value);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("payload", JsonSerializer.Serialize(payload, _json));
        command.Parameters.AddWithValue("correlation", $"test:{eventId:N}");
        command.Parameters.AddWithValue("actor_type", actorType);
        command.Parameters.AddWithValue("actor_id", (object?)actorId ?? DBNull.Value);
        command.Parameters.AddWithValue("schema", schema);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(cancellationToken);
        return eventId;
    }

    /// <summary><c>dining.stock-low</c> — consumed harmlessly by Notifications and Insights too.</summary>
    public Task<Guid> StockLowAsync(CancellationToken cancellationToken, int quantity = 3, string actorType = "System", Guid? actorId = null, Guid? id = null) =>
        PublishAsync("dining", "dining.stock-low", new { stockItemId = Guid.NewGuid(), name = "Cola", quantity, threshold = 5 }, cancellationToken, actorType, actorId, id);

    /// <summary>The tenant's executions (superuser: no RLS), oldest first.</summary>
    public Task<IReadOnlyList<ExecutionRow>> ExecutionsAsync(CancellationToken cancellationToken) => ExecutionRow.ListAsync(Database, TenantId, cancellationToken);

    /// <summary>Waits until the tenant has at least <paramref name="count"/> executions.</summary>
    public async Task<IReadOnlyList<ExecutionRow>> ExecutionsAsync(int count, CancellationToken cancellationToken, TimeSpan? timeout = null) =>
        await Eventually.UntilAsync(() => ExecutionsAsync(cancellationToken), rows => rows.Count >= count && rows.All(row => row.Status != "Running"), cancellationToken, timeout);

    public Task<long> CountAsync(string sql, CancellationToken cancellationToken) =>
        SqlHelpers.ScalarAsync<long>(Database.SuperuserConnectionString, sql, cancellationToken, ("tenant", TenantId.Value));
}

/// <summary>An execution row as the tests read it.</summary>
internal sealed record ExecutionRow(Guid Id, Guid RuleId, int RuleVersion, Guid TriggerEventId, string TriggerEventType, int Depth, Guid[] Chain, string Status, string? Code, JsonElement Results)
{
    public static async Task<IReadOnlyList<ExecutionRow>> ListAsync(PostgresFixture database, TenantId tenantId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, rule_id, rule_version, trigger_event_id, trigger_event_type, depth, chain, status, code, results::text
            FROM automation.executions WHERE tenant_id = @tenant ORDER BY created_at, id
            """,
            connection);
        command.Parameters.AddWithValue("tenant", tenantId.Value);
        var rows = new List<ExecutionRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ExecutionRow(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2), reader.GetGuid(3), reader.GetString(4), reader.GetInt32(5), reader.GetFieldValue<Guid[]>(6),
                reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8), JsonDocument.Parse(reader.GetString(9)).RootElement.Clone()));
        }

        return rows;
    }
}
