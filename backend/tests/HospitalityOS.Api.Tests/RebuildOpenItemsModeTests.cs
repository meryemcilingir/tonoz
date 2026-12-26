using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.Api.Tests;

/// <summary>
/// The deployment step after <c>migrate</c> (owner, 2026-12-26; deployment.md): <c>dotnet HospitalityOS.Api.dll
/// rebuild-open-items</c> runs as a real process with the application and platform roles, rebuilds the handover's open
/// items of every property and exits 0; a second run changes no row.
/// </summary>
public sealed class RebuildOpenItemsModeTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rebuild_open_items_mode_rebuilds_every_property_and_a_second_run_changes_nothing()
    {
        // Two demo hotels with real history (requests, orders, work orders) in a database of their own.
        var empty = await database.CreateEmptyDatabaseAsync(Token);
        var migrate = await ApiProcess.RunAsync(
            "migrate", new Dictionary<string, string> { ["ASPNETCORE_ENVIRONMENT"] = "Production", ["ConnectionStrings__Migrations"] = empty.Migrator }, Token);
        Assert.True(migrate.ExitCode == 0, migrate.Output);
        var seed = await ApiProcess.RunAsync("seed-templates", Environment(empty, SeedTemplatesModeTests.SnapshotPath()), Token);
        Assert.True(seed.ExitCode == 0, seed.Output);
        await using (var connection = new NpgsqlConnection(empty.Superuser))
        {
            await connection.OpenAsync(Token);
            await using var wipe = new NpgsqlCommand("DELETE FROM notifications.open_items", connection); // as before task 3.9
            await wipe.ExecuteNonQueryAsync(Token);
        }

        var first = await ApiProcess.RunAsync("rebuild-open-items", Environment(empty, null), Token);
        Assert.True(first.ExitCode == 0, $"First run failed (exit {first.ExitCode}):{System.Environment.NewLine}{first.Output}");
        Assert.Contains("Open items rebuilt for every property", first.Output, StringComparison.Ordinal);
        var rows = await RowsAsync(empty);
        Assert.NotEmpty(rows);

        var second = await ApiProcess.RunAsync("rebuild-open-items", Environment(empty, null), Token);
        Assert.True(second.ExitCode == 0, $"Second run failed (exit {second.ExitCode}):{System.Environment.NewLine}{second.Output}");
        Assert.Equal(rows, await RowsAsync(empty));
    }

    /// <summary>Like the compose service: the app and platform roles; no migrator.</summary>
    private static Dictionary<string, string> Environment(EmptyDatabase target, string? snapshot)
    {
        var environment = new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Demo",
            ["ConnectionStrings__Database"] = target.App,
            ["ConnectionStrings__Platform"] = target.Platform,
        };
        if (snapshot is not null)
        {
            environment["DemoTemplates__SnapshotPath"] = snapshot;
        }

        return environment;
    }

    private static async Task<List<string>> RowsAsync(EmptyDatabase target)
    {
        await using var connection = new NpgsqlConnection(target.Superuser);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            "SELECT concat_ws('|', id, kind, source_id, room_number, detail, amount, opened_at, closed_at) FROM notifications.open_items ORDER BY id", connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
