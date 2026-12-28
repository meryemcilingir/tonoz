using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Insights.Features.RoomBoard;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.Modules.Insights.Tests;

/// <summary>
/// The Insights rebuild (owner, 2026-12-14): the board comes back from the owning modules' state after its rows are lost,
/// the same as the events built it; a second run changes nothing but the sequences.
/// </summary>
public sealed class BoardRebuildTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_rebuild_restores_the_board_from_the_sources_and_a_second_run_gives_the_same_board()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        Assert.Equal(HttpStatusCode.Created, (await hotel.CheckInAsync(await hotel.ArrivalAsync(room, cancellationToken: Token), cancellationToken: Token)).Status);
        var arriving = hotel.Hotel.Type("STE").RoomIds[0];
        await hotel.ArrivalAsync(arriving, type: "STE", cancellationToken: Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        var before = await Eventually.UntilAsync(() => BoardAsync(supervisor), board => Room(board, room).GetProperty("occupancy").GetString() == "Occupied" && Room(board, arriving).GetProperty("arrivalToday").GetBoolean(), Token);

        // The read model is lost (a restore, a bug): every board row of the property goes.
        await using (var connection = new NpgsqlConnection(database.SuperuserConnectionString))
        {
            await connection.OpenAsync(Token);
            foreach (var table in new[] { "board_rooms", "board_room_types", "board_stays", "board_arrivals", "board_periods" })
            {
#pragma warning disable CA2100 // Constant table names.
                await using var delete = new NpgsqlCommand($"DELETE FROM insights.{table} WHERE tenant_id = @tenant", connection);
#pragma warning restore CA2100
                delete.Parameters.AddWithValue("tenant", hotel.Hotel.Tenant.TenantId.Value);
                await delete.ExecuteNonQueryAsync(Token);
            }
        }

        Assert.Empty((await BoardAsync(supervisor)).GetProperty("rooms").EnumerateArray());
        await RebuildAsync(hotel);
        var rebuilt = await BoardAsync(supervisor);
        Assert.Equal(Comparable(before), Comparable(rebuilt));
        Assert.Contains("Vip", Room(rebuilt, room).GetProperty("flags").EnumerateArray().Select(flag => flag.GetString()));

        await RebuildAsync(hotel);
        var again = await BoardAsync(supervisor);
        Assert.Equal(Comparable(rebuilt), Comparable(again));
        Assert.True(again.GetProperty("sequence").GetInt64() > rebuilt.GetProperty("sequence").GetInt64());
        hotel.Desk.Dispose();
    }

    private static async Task RebuildAsync(StayHotel hotel)
    {
        // One property, as the process mode runs it for each (PropertyJobRunner): the application role in that tenant.
        await using var scope = hotel.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RebuildBoard(), Token);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
    }

    private static async Task<JsonElement> BoardAsync(HttpClient client) => (await client.GetJsonAsync("/api/insights/room-board", Token)).Body;

    private static JsonElement Room(JsonElement board, Guid roomId) => board.GetProperty("rooms").EnumerateArray().Single(entry => entry.GetProperty("roomId").GetGuid() == roomId);

    /// <summary>Every room's dimensions and flags, without the sequences (they grow with every change).</summary>
    private static List<string> Comparable(JsonElement board) =>
        [.. board.GetProperty("rooms").EnumerateArray().Select(entry =>
        {
            var copy = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(entry.GetRawText())!;
            copy.Remove("sequence");
            return JsonSerializer.Serialize(copy);
        }).Order(StringComparer.Ordinal)];
}
