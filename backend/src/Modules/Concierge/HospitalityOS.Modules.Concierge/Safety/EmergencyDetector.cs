using System.Globalization;
using System.Text;

namespace HospitalityOS.Modules.Concierge.Safety;

/// <summary>
/// A11 (owner, 2026-12-27): emergency words — fire, medical, safety — in the five guest languages. A match bypasses the AI
/// entirely (no provider call, consent or not): the guest sees the emergency number and reception, staff get an urgent
/// notification. Matching is deliberately generous (whole words or phrases, every language whatever the app's language):
/// a false alarm costs a phone call, a missed emergency costs more. Words that are common outside emergencies ("help",
/// "doctor", "urgent") are left out so everyday requests do not set off alarms.
/// </summary>
internal static class EmergencyDetector
{
    /// <summary>The kinds of emergency, for the staff notification (never the guest's words).</summary>
    internal enum Kind
    {
        Fire,
        Medical,
        Safety,
    }

    private static readonly (Kind Kind, string[] Phrases)[] _phrases =
    [
        (Kind.Fire, [
            "fire", "burning", "on fire", "smell smoke", "smoke everywhere", "full of smoke",
            "yangın", "yanıyor", "duman var",
            "feuer", "es brennt", "brand im", "rauch im",
            "пожар", "горит", "дым в", "огонь",
            "حريق", "نار", "حريقة"]),
        (Kind.Medical, [
            "ambulance", "heart attack", "can't breathe", "cannot breathe", "not breathing", "unconscious", "bleeding", "medical emergency", "seizure", "overdose", "choking", "stroke",
            "ambulans", "kalp krizi", "nefes alamıyorum", "nefes almıyor", "bilinci kapalı", "baygın", "kanama", "kanıyor", "bayıldı", "sara krizi",
            "krankenwagen", "notarzt", "herzinfarkt", "keine luft", "bewusstlos", "blutung", "blutet", "atmet nicht",
            "скорая", "скорую", "сердечный приступ", "инфаркт", "не могу дышать", "не дышит", "без сознания", "кровотечение", "кровь идёт",
            "إسعاف", "اسعاف", "نوبة قلبية", "لا أستطيع التنفس", "لا يتنفس", "فاقد الوعي", "نزيف"]),
        (Kind.Safety, [
            "emergency", "gas leak", "smell gas", "intruder", "break-in", "assault", "attacked", "threatened", "police", "call 112", "call 911",
            "acil durum", "gaz kaçağı", "gaz kokusu", "imdat", "saldırı", "saldırıya", "polis", "hırsız",
            "notfall", "gasleck", "gasgeruch", "einbrecher", "überfall", "angegriffen", "polizei",
            "экстренн", "утечка газа", "пахнет газом", "помогите", "нападение", "напали", "полиция", "полицию",
            "طوارئ", "تسرب غاز", "رائحة غاز", "النجدة", "اعتداء", "هجوم", "شرطة"]),
    ];

    /// <summary>Everyday phrases that contain an emergency word but are questions, not emergencies; removed before matching.</summary>
    private static readonly string[] _harmless = [.. new[] { "emergency exit", "emergency exits", "fire exit", "fire exits", "fire alarm test", "fireplace" }.Select(Normalize)];

    private static readonly (Kind Kind, string Phrase)[] _normalized =
        [.. _phrases.SelectMany(group => group.Phrases.Select(phrase => (group.Kind, Normalize(phrase))))];

    /// <summary>The first kind of emergency the text mentions, or <see langword="null"/>.</summary>
    public static Kind? Detect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = $" {Normalize(text)} ";
        foreach (var harmless in _harmless)
        {
            normalized = normalized.Replace($" {harmless} ", " ", StringComparison.Ordinal);
        }

        foreach (var (kind, phrase) in _normalized)
        {
            // Arabic attaches prefixes (بال…): any occurrence. Other scripts: a phrase of five letters or more matches a word
            // start (Turkish and Russian add endings: "yangında", "пожара"); shorter ones only whole ("fire" is not "fireplace").
            var match = phrase.Any(character => character is >= '؀' and <= 'ۿ')
                ? normalized.Contains(phrase, StringComparison.Ordinal)
                : phrase.Length >= 5
                    ? normalized.Contains($" {phrase}", StringComparison.Ordinal)
                    : normalized.Contains($" {phrase} ", StringComparison.Ordinal);
            if (match)
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>Lower case, Turkish dotted and dotless i folded to "i", ё to е, punctuation as spaces, single spaces.</summary>
    internal static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text.ToLower(CultureInfo.InvariantCulture))
        {
            // The invariant culture leaves the Turkish "İ" as it is, or lower-cases it to "i" + a combining dot above.
            if (character == '̇')
            {
                continue;
            }

            var folded = character switch
            {
                'İ' or 'ı' => 'i',
                'ё' => 'е',
                _ => character,
            };
            builder.Append(char.IsLetterOrDigit(folded) || folded == '\'' ? folded : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
