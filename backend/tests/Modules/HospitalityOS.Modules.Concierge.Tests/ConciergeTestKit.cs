using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Concierge.Ai;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>The menu of a concierge test: room service with a club sandwich (EUR 14.50) and cola (EUR 3.50).</summary>
internal sealed record ChatMenu(Guid OutletId, Guid Sandwich, Guid Cola);

/// <summary>Shared steps of the concierge tests (tasks 4.1–4.3): a host with a recording provider, a guest in house, the chat.</summary>
internal static class ConciergeTestKit
{
    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A host whose provider is <paramref name="provider"/> (default: the real simulated provider behind a recorder). The
    /// outbox is off here: the shared host turns this host's events into notifications.
    /// </summary>
    public static async Task<ApiFactory> HostAsync(PostgresFixture database, RecordingProvider provider, Dictionary<string, string>? settings = null)
    {
        var all = new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" };
        foreach (var (key, value) in settings ?? [])
        {
            all[key] = value;
        }

        var api = new ApiFactory(database, configureServices: services => services.Replace(ServiceDescriptor.Scoped<IAiProvider>(_ => provider)), settings: all);
        await api.StartAsync();
        return api;
    }

    public static async Task<(StayHotel Hotel, HttpClient Guest, Guid Stay)> GuestInHouseAsync(PostgresFixture database, ApiFactory host, bool consent = true, int roomIndex = 0)
    {
        var hotel = await database.StayHotelAsync(Token, host);
        var (stay, guest) = await CheckInAsync(database, hotel, roomIndex);
        if (consent)
        {
            await ConsentAsync(guest, true);
        }

        return (hotel, guest, stay);
    }

    public static async Task<(Guid Stay, HttpClient Guest)> CheckInAsync(PostgresFixture database, StayHotel hotel, int roomIndex)
    {
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[roomIndex], nights: 3, cancellationToken: Token);
        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(checkedIn.Status == HttpStatusCode.Created, checkedIn.ToString());
        var stay = checkedIn.Body.GetProperty("id").GetGuid();

        // The consent belongs to the stay's guest profile, known to Guests once the check-in event arrived.
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guests.stay_history WHERE stay_id = @s", Token, ("s", stay)),
            count => count > 0,
            Token);
        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        Assert.True(qr.Status == HttpStatusCode.OK, qr.ToString());
        var url = qr.Body.GetProperty("url").GetString()!;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        var client = hotel.Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        var session = await client.PostJsonAsync("/api/guest/sessions", new { token }, Token);
        Assert.True(session.Status == HttpStatusCode.OK, session.ToString());
        return (stay, client.WithBearer(session.Body.GetProperty("accessToken").GetString()!));
    }

    public static async Task ConsentAsync(HttpClient guest, bool granted)
    {
        var response = await guest.PutJsonAsync("/api/guest/consents", new { type = "AiProcessing", granted }, Token);
        Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
    }

    /// <summary>Sends a chat message; returns the conversation after the reply.</summary>
    public static async Task<JsonElement> SayAsync(HttpClient guest, string text, string language = "en")
    {
        var response = await guest.PostJsonAsync("/api/guest/concierge/messages", new { text, language }, Token);
        Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
        return response.Body;
    }

    /// <summary>The last assistant message of a conversation.</summary>
    public static JsonElement LastReply(JsonElement conversation) =>
        conversation.GetProperty("messages").EnumerateArray().Last(message => message.GetProperty("role").GetString() == "Assistant");

    public static IReadOnlyList<JsonElement> Proposals(JsonElement conversation) => [.. conversation.GetProperty("proposals").EnumerateArray()];

    public static async Task<ChatMenu> MenuAsync(StayHotel hotel)
    {
        using var manager = await hotel.Database.SignInAsync(hotel.Hotel.Tenant, "FBM", Token, api: hotel.Api);
        var outlet = await manager.PostJsonAsync("/api/dining/outlets", new { code = "ROOM-SERVICE", name = new { en = "Room service", tr = "Oda servisi" }, acceptTimeoutMinutes = 15 }, Token);
        Assert.True(outlet.Status == HttpStatusCode.Created, outlet.ToString());
        var outletId = outlet.Body.GetProperty("id").GetGuid();
        var section = await manager.PostJsonAsync($"/api/dining/outlets/{outletId}/sections", new { name = new { en = "All day", tr = "Gün boyu" }, sortOrder = 1 }, Token);
        Assert.True(section.Status == HttpStatusCode.Created, section.ToString());
        var sectionId = section.Body.GetProperty("id").GetGuid();
        var sandwich = await ItemAsync(manager, sectionId, new { en = "Club sandwich", tr = "Kulüp sandviç" }, "14.50", ["Gluten", "Eggs"]);
        var cola = await ItemAsync(manager, sectionId, new { en = "Cola", tr = "Kola" }, "3.50", []);
        return new ChatMenu(outletId, sandwich, cola);
    }

    public static async Task KnowledgeAsync(StayHotel hotel, string language, string title, string body)
    {
        var created = await hotel.Manager.PostJsonAsync("/api/concierge/knowledge", new { language, title, body, isActive = true }, Token);
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
    }

    private static async Task<Guid> ItemAsync(HttpClient manager, Guid sectionId, object name, string price, string[] allergens)
    {
        var item = await manager.PostJsonAsync(
            "/api/dining/menu-items",
            new { sectionId, name, price = new { amount = price, currency = "EUR" }, allergens, station = "Kitchen", sortOrder = 1 },
            Token);
        Assert.True(item.Status == HttpStatusCode.Created, item.ToString());
        return item.Body.GetProperty("id").GetGuid();
    }
}

/// <summary>
/// Records every chat turn the provider is asked; answers with the real simulated provider, or with scripted results
/// queued in <see cref="Script"/> (one per call) — the way a test plays a model that misbehaves.
/// </summary>
internal sealed class RecordingProvider : IAiProvider
{
    private readonly SimulatedAiProvider _simulated = new();
    private readonly ConcurrentQueue<AiTurnRequest> _turns = new();

    public ConcurrentQueue<AiTurnResult> Script { get; } = new();

    public IReadOnlyList<AiTurnRequest> Turns => [.. _turns];

    public string Name => "Recording";

    public bool IsSimulated => true;

    public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken) =>
        _simulated.TranslateAsync(text, sourceLanguage, targetLanguage, cancellationToken);

    public Task<AiTurnResult> CompleteAsync(AiTurnRequest request, CancellationToken cancellationToken)
    {
        _turns.Enqueue(request);
        return Script.TryDequeue(out var scripted) ? Task.FromResult(scripted) : _simulated.CompleteAsync(request, cancellationToken);
    }
}
