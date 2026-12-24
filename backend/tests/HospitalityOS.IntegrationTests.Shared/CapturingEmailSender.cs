using System.Collections.Concurrent;
using HospitalityOS.BuildingBlocks.Infrastructure.Email;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// The API's <see cref="IEmailSender"/> in tests (ApiFactory): keeps every message it was asked to send, or fails like an
/// unreachable SMTP server while <see cref="Failing"/> is set. Tests read links from the captured messages, as the
/// recipient would from their inbox.
/// </summary>
public sealed class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<OutgoingEmail> _sent = new();

    /// <summary>While true every send throws (connection refused), so the queue marks the message <c>Failed</c>.</summary>
    public bool Failing { get; set; }

    public IReadOnlyCollection<OutgoingEmail> Sent => [.. _sent];

    public Task SendAsync(OutgoingEmail message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Failing)
        {
            throw new IOException("SMTP server not reachable (test).");
        }

        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>The messages sent to <paramref name="to"/> so far, oldest first.</summary>
    public IReadOnlyList<OutgoingEmail> To(string to) =>
        [.. _sent.Where(message => string.Equals(message.To, to, StringComparison.OrdinalIgnoreCase))];

    /// <summary>Waits until <paramref name="count"/> messages went to <paramref name="to"/>; returns the latest.</summary>
    public async Task<OutgoingEmail> LatestToAsync(string to, CancellationToken cancellationToken, int count = 1)
    {
        var messages = await Eventually.UntilAsync(() => Task.FromResult(To(to)), found => found.Count >= count, cancellationToken, TimeSpan.FromSeconds(10));
        return messages.Count >= count ? messages[^1] : throw new InvalidOperationException($"Expected {count} e-mail(s) to the recipient, got {messages.Count}.");
    }

    /// <summary>The secret of the link in <paramref name="message"/> (the URL fragment <c>#t=…</c>).</summary>
    public static string SecretOf(OutgoingEmail message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = message.TextBody;
        var start = text.IndexOf("#t=", StringComparison.Ordinal) + 3;
        var end = text.IndexOfAny([' ', '\n', '\r'], start);
        return Uri.UnescapeDataString(end < 0 ? text[start..] : text[start..end]);
    }
}
