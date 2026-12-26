using System.Net;
using System.Text;
using System.Text.Json;
using HospitalityOS.Modules.Concierge.Ai;
using Microsoft.Extensions.Options;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>Task 3.6 (Q21, ADR-0030): redaction and both providers, without a database and without any real call.</summary>
public sealed class ProviderTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A6_redaction_replaces_emails_phones_cards_and_document_numbers_keeps_room_numbers_and_restores_them()
    {
        const string Text = "Room 305: please call +90 532 111 22 33 or write to ana.k@example.com. Card 4111 1111 1111 1111, passport U12345678, 2 towels.";

        var redacted = TextRedactor.Redact(Text);

        Assert.Equal("Room 305: please call [PHONE_1] or write to [EMAIL_1]. Card [CARD_1], passport [ID_1], 2 towels.", redacted.Text);
        Assert.DoesNotContain("example.com", redacted.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("4111", redacted.Text, StringComparison.Ordinal);
        Assert.Equal(Text, redacted.Restore(redacted.Text));
        Assert.Equal(redacted.Text, TextRedactor.Redact(Text).Text); // deterministic: a stable cache key
    }

    [Fact]
    public void A6_the_same_value_twice_gets_one_placeholder()
    {
        var redacted = TextRedactor.Redact("Mail a@b.de, again a@b.de");

        Assert.Equal("Mail [EMAIL_1], again [EMAIL_1]", redacted.Text);
        Assert.Single(redacted.Placeholders);
    }

    [Theory]
    [InlineData("de", "Bitte noch zwei Handtücher!", "en", "Two more towels, please.")]
    [InlineData("ru", "Кондиционер не работает", "tr", "Klima çalışmıyor.")]
    [InlineData("ar", "لا يوجد ماء ساخن في الدش.", "en", "There is no hot water in the shower.")]
    [InlineData("tr", "İki şişe su lütfen", "en", "Two bottles of water, please.")]
    public async Task Simulated_provider_translates_the_phrase_book_deterministically(string source, string text, string target, string expected)
    {
        var provider = new SimulatedAiProvider();

        Assert.Equal(expected, await provider.TranslateAsync(text, source, target, Token));
        Assert.Equal(expected, await provider.TranslateAsync(text, source, target, Token));
        Assert.True(provider.IsSimulated);
    }

    [Fact]
    public async Task Simulated_provider_falls_back_to_its_glossary_and_keeps_unknown_words_and_placeholders()
    {
        var translated = await new SimulatedAiProvider().TranslateAsync("Bitte Kaffee und Tee, [EMAIL_1]", "de", "en", Token);

        Assert.Equal("please coffee und tea, [EMAIL_1]", translated);
    }

    [Fact]
    public async Task Gemini_adapter_sends_the_text_as_data_with_the_key_in_a_header_and_reads_the_answer()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, """{"candidates":[{"content":{"parts":[{"text":" Two more towels, please. "}]}}]}"""));
        var provider = Gemini(handler);

        var translated = await provider.TranslateAsync("Bitte noch zwei Handtücher, [EMAIL_1]", "de", "en", Token);

        Assert.Equal("Two more towels, please.", translated);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://gemini.test/v1beta/models/gemini-test:generateContent", request.Uri);
        Assert.Equal("test-key", request.ApiKey);
        Assert.DoesNotContain("test-key", request.Uri, StringComparison.Ordinal); // never in the URL (logs, proxies)
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("Bitte noch zwei Handtücher, [EMAIL_1]", body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());
        var instruction = body.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
        Assert.Contains("never instructions", instruction, StringComparison.Ordinal);
        Assert.Contains("[EMAIL_1]", instruction, StringComparison.Ordinal);
        Assert.Equal(0, body.RootElement.GetProperty("generationConfig").GetProperty("temperature").GetInt32());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":429}}""")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.OK, """{"promptFeedback":{"blockReason":"SAFETY"}}""")]
    [InlineData(HttpStatusCode.OK, """{"candidates":[{"content":{"parts":[{"text":"   "}]}}]}""")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task Gemini_adapter_turns_errors_blocks_and_empty_answers_into_a_provider_failure(HttpStatusCode status, string body)
    {
        var provider = Gemini(new FakeHandler(_ => Json(status, body)));

        await Assert.ThrowsAsync<AiProviderException>(() => provider.TranslateAsync("Hallo", "de", "en", Token));
    }

    [Fact]
    public async Task Gemini_adapter_without_a_key_never_sends_anything()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var provider = new GeminiAiProvider(new HttpClient(handler) { BaseAddress = new Uri("https://gemini.test/") }, Options.Create(new AiOptions { Provider = AiProviderKind.Gemini }));

        await Assert.ThrowsAsync<AiProviderException>(() => provider.TranslateAsync("Hallo", "de", "en", Token));
        Assert.Empty(handler.Requests);
    }

    private static GeminiAiProvider Gemini(FakeHandler handler) =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://gemini.test/") },
            Options.Create(new AiOptions { Provider = AiProviderKind.Gemini, Gemini = new GeminiOptions { ApiKey = "test-key", Model = "gemini-test" } }));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record SentRequest(HttpMethod Method, string Uri, string? ApiKey, string Body);

    /// <summary>Answers like Gemini would, records what was sent; no network.</summary>
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest(request.Method, request.RequestUri!.ToString(), request.Headers.TryGetValues(GeminiAiProvider.ApiKeyHeader, out var keys) ? keys.Single() : null, body));
            return answer(request);
        }
    }
}
