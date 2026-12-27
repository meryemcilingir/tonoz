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
        // Later placeholders may hold earlier ones (an address around a name): the last first.
        foreach (var (placeholder, original) in Placeholders.Reverse())
        {
            result.Replace(placeholder, original);
        }

        return result.ToString();
    }
}

/// <summary>
/// Redaction before any provider sees a guest's text (A6, CLAUDE.md §5: personal data never reaches an AI provider
/// unredacted). In this order, each kind numbered on its own:
/// <list type="number">
/// <item><c>[NAME_n]</c>, <c>[EMAIL_n]</c>, <c>[PHONE_n]</c> — the guest's own name, e-mail and phone as Guests knows them (task 4.3), wherever they appear, any case.</item>
/// <item><c>[NAME_n]</c> — a name the guest introduces: "my name is …", "ich heiße …", "benim adım …", "меня зовут …", "اسمي …" (one or two words).</item>
/// <item><c>[IBAN_n]</c> — bank account numbers (two letters, two digits, 11–30 more characters, spaces allowed).</item>
/// <item><c>[ADDRESS_n]</c> — street addresses in the five languages' usual forms ("12 Baker Street", "Hauptstraße 5", "Atatürk Caddesi No: 12", "улица Ленина, д. 5", "شارع الملك 12").</item>
/// <item><c>[EMAIL_n]</c>, <c>[CARD_n]</c> (13–19 digits), <c>[PHONE_n]</c> (7–12 digits), <c>[ID_n]</c> (one or two letters and 6–9 digits).</item>
/// </list>
/// Room numbers and quantities (up to 6 digits) stay. Deterministic: the same text gives the same placeholders, so the
/// cache key of a redacted text is stable. A name nobody introduces and Guests does not know is not found — names need a
/// model; the known-name list is the reliable part ◆.
/// </summary>
internal static partial class TextRedactor
{
    public static RedactedText Redact(string text) => Redact(text, []);

    public static RedactedText Redact(string text, IReadOnlyList<string> knownTerms)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(knownTerms);
        var state = new State();
        var result = text;
        foreach (var term in knownTerms.Where(term => term.Length >= 2).OrderByDescending(term => term.Length))
        {
            // Whole words only, never a part of an e-mail address ("grace" in "grace.h@example.org").
            var pattern = new Regex($@"(?<![\p{{L}}\p{{N}}@.]){Regex.Escape(term)}(?![\p{{L}}\p{{N}}@]|\.[\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            var kind = term.Contains('@', StringComparison.Ordinal) ? "EMAIL" : term.Count(char.IsAsciiDigit) >= 7 ? "PHONE" : "NAME";
            result = pattern.Replace(result, match => state.Placeholder(kind, match.Value));
        }

        result = Introduction().Replace(result, match => match.Groups["lead"].Value + state.Placeholder("NAME", match.Groups["name"].Value));
        result = Iban().Replace(result, match => state.Placeholder("IBAN", match.Value));
        result = Address().Replace(result, match => state.Placeholder("ADDRESS", match.Value));
        result = Sensitive().Replace(result, match => KindOf(match.Value) is { } kind ? state.Placeholder(kind, match.Value) : match.Value);
        return new RedactedText(result, state.Placeholders);
    }

    private sealed class State
    {
        private readonly Dictionary<string, int> _counters = new(StringComparer.Ordinal);

        public Dictionary<string, string> Placeholders { get; } = new(StringComparer.Ordinal);

        /// <summary>The same value gets the same placeholder; another spelling ("AYŞE", "Ayşe") its own, so it comes back as written.</summary>
        public string Placeholder(string kind, string value)
        {
            var existing = Placeholders.FirstOrDefault(pair => pair.Key.StartsWith($"[{kind}_", StringComparison.Ordinal) && string.Equals(pair.Value, value, StringComparison.Ordinal)).Key;
            if (existing is not null)
            {
                return existing;
            }

            _counters[kind] = _counters.GetValueOrDefault(kind) + 1;
            var placeholder = $"[{kind}_{_counters[kind]}]";
            Placeholders[placeholder] = value;
            return placeholder;
        }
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

    // "my name is Anna Schmidt" — Latin names start upper case (so "I am hungry" stays); Cyrillic too; Arabic has no case.
    [GeneratedRegex(
        @"(?<lead>\b(?i:my name is|i am|i'm|this is|ich heiße|ich heisse|mein name ist|benim adım|adım|ismim|benim ismim)\s+)(?<name>\p{Lu}[\p{L}'\-]+(?:\s+\p{Lu}[\p{L}'\-]+)?)"
        + @"|(?<lead>(?i:меня зовут|моё имя|мое имя)\s+)(?<name>\p{Lu}[\p{L}\-]+(?:\s+\p{Lu}[\p{L}\-]+)?)"
        + @"|(?<lead>(?:اسمي|إسمي)\s+)(?<name>\p{L}+(?:\s+\p{L}+)?)",
        RegexOptions.CultureInvariant)]
    private static partial Regex Introduction();

    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]{4}){2,7}(?:[ ]?[A-Z0-9]{1,4})?\b", RegexOptions.CultureInvariant)]
    private static partial Regex Iban();

    [GeneratedRegex(
        @"\b\d{1,5}\s+(?:\p{Lu}\p{L}+\s+){1,3}(?:Street|St\.|Road|Rd\.|Avenue|Ave\.|Lane|Boulevard)"
        + @"|\b\p{Lu}\p{L}*(?:straße|strasse|weg|allee|platz|gasse)\s+\d{1,4}[a-z]?\b"
        + @"|\b(?:\p{Lu}\p{L}+\s+){1,3}(?:Sokak|Sokağı|Sok\.|Caddesi|Cad\.|Bulvarı|Mahallesi|Mah\.)(?:,?\s*No\s*:?\s*\d{1,4}(?:/\d{1,4})?)?"
        + @"|(?:ул\.|улица|проспект|пр\.)\s+\p{Lu}[\p{L}\-]+,?\s*(?:д\.|дом)?\s*\d{1,4}"
        + @"|شارع\s+\p{L}+(?:\s+\p{L}+)?(?:\s+\d{1,4})?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
