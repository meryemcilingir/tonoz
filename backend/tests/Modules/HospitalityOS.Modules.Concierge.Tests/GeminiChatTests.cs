using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalityOS.Modules.Concierge.Ai;
using Microsoft.Extensions.Options;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>
/// Task 4.4 (ADR-0033 §7): the Gemini adapter's chat turn against answers in the shape of real <c>generateContent</c>
/// responses (<c>Fixtures/Gemini</c>) — function calls, text with thoughts, blocked and empty answers, HTTP errors — and the
/// request it builds. No key, no real call; the live evaluation is the manual workflow "Concierge evaluation (Gemini)".
/// </summary>
public sealed class GeminiChatTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly AiToolSpec _menu = new("get_menu", "Look up room-service dishes.", """{"type":"object","properties":{"query":{"type":"string"}}}""");

    [Fact]
    public void The_request_carries_the_instructions_the_redacted_conversation_tool_calls_results_and_tools_as_Gemini_expects()
    {
        var call = new AiToolCall("call-1", "get_menu", """{"query":"club sandwich"}""");
        var request = new AiTurnRequest(
            "SYSTEM", "en", [AiMessage.Guest("Can I get a club sandwich? Mail [EMAIL_1]"), AiMessage.Calls([call]), AiMessage.Result(call, """{"source":"room_service_menu","items":[]}""")], [_menu]);

        var body = GeminiAiProvider.ChatBody(request);

        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Gemini", "chat-request.json")));
        Assert.True(JsonNode.DeepEquals(expected, body), body.ToJsonString());
    }

    [Fact]
    public async Task A_function_call_comes_back_with_its_arguments_and_the_tokens_and_the_key_travels_only_in_the_header()
    {
        var handler = new FakeHandler(_ => Fixture("function-call.json"));
        var provider = Gemini(handler);

        var result = await provider.CompleteAsync(new AiTurnRequest("SYSTEM", "en", [AiMessage.Guest("Club sandwich and a cola?")], [_menu]), Token);

        var call = Assert.Single(result.ToolCalls);
        Assert.Equal("get_menu", call.Name);
        Assert.Equal("club sandwich cola", JsonDocument.Parse(call.ArgumentsJson).RootElement.GetProperty("query").GetString());
        Assert.Null(result.Text);
        Assert.Equal((912, 18), (result.InputTokens, result.OutputTokens));
        var sent = Assert.Single(handler.Requests);
        Assert.Equal("https://gemini.test/v1beta/models/gemini-test:generateContent", sent.Uri);
        Assert.Equal("test-key", sent.ApiKey);
        Assert.DoesNotContain("test-key", sent.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Several_calls_in_one_answer_are_returned_in_order_with_their_text()
    {
        var result = await Gemini(new FakeHandler(_ => Fixture("two-function-calls.json"))).CompleteAsync(new AiTurnRequest("SYSTEM", "en", [AiMessage.Guest("x")], [_menu]), Token);

        Assert.Equal(["place_room_service_order", "set_privacy_status"], result.ToolCalls.Select(call => call.Name));
        Assert.Equal(["call-1", "call-2"], result.ToolCalls.Select(call => call.Id));
        Assert.Equal(2, JsonDocument.Parse(result.ToolCalls[0].ArgumentsJson).RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal("I'll prepare that order for you.", result.Text);
    }

    [Fact]
    public async Task Thoughts_are_never_shown_to_the_guest()
    {
        var result = await Gemini(new FakeHandler(_ => Fixture("text-with-thought.json"))).CompleteAsync(new AiTurnRequest("SYSTEM", "en", [AiMessage.Guest("Breakfast?")], []), Token);

        Assert.Equal("Breakfast is served from 07:00 to 10:30 in the Garden Room.", result.Text);
        Assert.Empty(result.ToolCalls);
    }

    [Theory]
    [InlineData("blocked.json")]
    [InlineData("empty-candidate.json")]
    public async Task A_blocked_or_empty_answer_is_a_provider_failure(string fixture) =>
        await Assert.ThrowsAsync<AiProviderException>(() => Gemini(new FakeHandler(_ => Fixture(fixture))).CompleteAsync(new AiTurnRequest("SYSTEM", "en", [AiMessage.Guest("x")], []), Token));

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task An_HTTP_error_is_a_provider_failure(HttpStatusCode status) =>
        await Assert.ThrowsAsync<AiProviderException>(() =>
            Gemini(new FakeHandler(_ => new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }))
                .CompleteAsync(new AiTurnRequest("SYSTEM", "en", [AiMessage.Guest("x")], []), Token));

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        var handler = new FakeHandler(_ => Fixture("function-call.json"));
        var provider = new GeminiAiProvider(new HttpClient(handler) { BaseAddress = new Uri("https://gemini.test/") }, Options.Create(new AiOptions { Provider = AiProviderKind.Gemini }));

        await Assert.ThrowsAsync<AiProviderException>(() => provider.CompleteAsync(new AiTurnRequest("SYSTEM", "en", [AiMessage.Guest("x")], []), Token));
        Assert.Empty(handler.Requests);
    }

    private static GeminiAiProvider Gemini(FakeHandler handler) =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://gemini.test/") },
            Options.Create(new AiOptions { Provider = AiProviderKind.Gemini, Gemini = new GeminiOptions { ApiKey = "test-key", Model = "gemini-test" } }));

    private static HttpResponseMessage Fixture(string name) =>
        new(HttpStatusCode.OK) { Content = new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Gemini", name)), Encoding.UTF8, "application/json") };

    private sealed record SentRequest(string Uri, string? ApiKey, string Body);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest(request.RequestUri!.ToString(), request.Headers.TryGetValues(GeminiAiProvider.ApiKeyHeader, out var keys) ? keys.Single() : null, body));
            return answer(request);
        }
    }
}
