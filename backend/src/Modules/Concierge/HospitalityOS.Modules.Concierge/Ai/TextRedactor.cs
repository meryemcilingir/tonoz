using System.Text;
using System.Text.RegularExpressions;

namespace HospitalityOS.Modules.Concierge.Ai;

/// <summary>A text with personal data replaced by placeholders, and the way back.</summary>
internal sealed record RedactedText(string Text, IReadOnlyDictionary<string, string> Placeholders)
{
    /// <summary>Puts the original values back into <paramref name="translated"/> (placeholders the provider kept).</summary>
    public string Restore(string translated)
    {
        ArgumentNullException.ThrowIfNull(translated);
        var result = new StringBuilder(translated);
        foreach (var (placeholder, original) in Placeholders)
        {
            result.Replace(placeholder, original);
        }

        return result.ToString();
    }
}

/// <summary>
/// Redaction before any provider sees a guest's text (A6, CLAUDE.md §5: personal data never reaches an AI provider
/// unredacted): e-mail addresses, card-like numbers (13–19 digits), phone numbers (7–12 digits) and document numbers
/// (one or two letters and 6–9 digits) become <c>[EMAIL_1]</c>, <c>[CARD_1]</c>, <c>[PHONE_1]</c>, <c>[ID_1]</c>. Room
/// numbers and quantities (up to 6 digits) stay. Names cannot be found reliably without a model; the multilingual name
/// and address redaction comes with the concierge (task 4.3). Deterministic: the same text gives the same placeholders,
/// so the cache key of a redacted text is stable.
/// </summary>
internal static partial class TextRedactor
{
    public static RedactedText Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var placeholders = new Dictionary<string, string>(StringComparer.Ordinal);
        var counters = new Dictionary<string, int>(StringComparer.Ordinal);
        var redacted = Sensitive().Replace(text, match =>
        {
            var kind = KindOf(match.Value);
            if (kind is null)
            {
                return match.Value;
            }

            var existing = placeholders.FirstOrDefault(pair => pair.Value == match.Value).Key;
            if (existing is not null)
            {
                return existing;
            }

            counters[kind] = counters.GetValueOrDefault(kind) + 1;
            var placeholder = $"[{kind}_{counters[kind]}]";
            placeholders[placeholder] = match.Value;
            return placeholder;
        });
        return new RedactedText(redacted, placeholders);
    }

    private static string? KindOf(string value)
    {
        if (value.Contains('@', StringComparison.Ordinal))
        {
            return "EMAIL";
        }

        if (char.IsLetter(value[0]))
        {
            return "ID";
        }

        var digits = value.Count(char.IsAsciiDigit);
        return digits switch
        {
            >= 13 and <= 19 => "CARD",
            >= 7 => "PHONE",
            _ => null,
        };
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}|\b[A-Za-z]{1,2}\d{6,9}\b|\+?\d[\d \-().]{5,22}\d", RegexOptions.CultureInvariant)]
    private static partial Regex Sensitive();
}
