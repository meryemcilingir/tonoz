using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>A seeded automation rule with one execution (task 5.2): for routes that take a rule or an execution id.</summary>
public sealed record SeededAutomation(Guid RuleId, Guid ExecutionId);

public static class AutomationSeed
{
    public const string RuleName = "Seeded rule of tenant B";

    /// <summary>An enabled rule of the hotel (low stock → notify F&amp;B), owned by <paramref name="owner"/>, and one finished execution of it.</summary>
    public static async Task<SeededAutomation> SeedAutomationAsync(this PostgresFixture database, SeededHotel hotel, Guid owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var ruleId = Guid.CreateVersion7();
        var executionId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO automation.rules (id, tenant_id, property_id, name, trigger, conditions, actions, is_enabled, is_deleted, version, template_key, owner_id, created_at, updated_at)
            VALUES (@rule, @tenant_id, @property_id, @name, 'dining.stock-low', NULL,
                    '[{"type":"notify","params":{"audience":"FoodAndBeverage","message":"Seeded message of tenant B"}}]', true, false, 1, NULL, @owner, @now, @now);
            INSERT INTO automation.executions (id, tenant_id, property_id, rule_id, rule_version, rule_name, trigger_event_id, trigger_event_type, trigger_occurred_at,
                correlation_id, depth, chain, status, code, results, room_id, stay_id, request_id, created_at, finished_at)
            VALUES (@execution, @tenant_id, @property_id, @rule, 1, @name, @event, 'dining.stock-low', @now, NULL, 1, ARRAY[]::uuid[], 'Succeeded', NULL,
                    '[{"index":0,"type":"notify","outcome":"Succeeded","code":null,"entityId":null}]', NULL, NULL, NULL, @now, @now);
            """,
            cancellationToken,
            ("rule", ruleId),
            ("execution", executionId),
            ("event", Guid.CreateVersion7()),
            ("name", RuleName),
            ("owner", owner),
            ("now", TestClock.Now),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return new SeededAutomation(ruleId, executionId);
    }
}
