using System.Globalization;
using System.Text;

namespace HospitalityOS.Modules.Concierge.Ai;

/// <summary>
/// The default provider (Q21): deterministic, local, free. Translation from a small phrase book of the typical guest
/// requests in the five guest-app languages (EN, TR, DE, RU, AR), then word by word from a glossary; words it does not
/// know stay as written. Screens label its output "simulated translation" — it is not a model and never claims to be.
/// Placeholders of the redaction (<c>[EMAIL_1]</c>) are words it does not know, so they survive. The concierge's turns
/// (v0.3) come from scripted intents with real tool calls.
/// </summary>
internal sealed class SimulatedAiProvider : IAiProvider
{
    /// <summary>Whole requests: one row per meaning, the same sentence in each language.</summary>
    private static readonly IReadOnlyList<IReadOnlyDictionary<string, string>> _phrases =
    [
        Phrase("Two more towels, please.", "İki havlu daha lütfen.", "Bitte noch zwei Handtücher.", "Ещё два полотенца, пожалуйста.", "منشفتان إضافيتان من فضلك."),
        Phrase("The air conditioning is not working.", "Klima çalışmıyor.", "Die Klimaanlage funktioniert nicht.", "Кондиционер не работает.", "المكيف لا يعمل."),
        Phrase("Could I have an extra pillow?", "Ekstra bir yastık alabilir miyim?", "Kann ich ein zusätzliches Kissen bekommen?", "Можно ещё одну подушку?", "هل يمكنني الحصول على وسادة إضافية؟"),
        Phrase("Please clean the room after 2 pm.", "Lütfen odayı saat 14'ten sonra temizleyin.", "Bitte reinigen Sie das Zimmer nach 14 Uhr.", "Пожалуйста, уберите номер после 14:00.", "يرجى تنظيف الغرفة بعد الساعة الثانية ظهرًا."),
        Phrase("There is no hot water in the shower.", "Duşta sıcak su yok.", "In der Dusche gibt es kein warmes Wasser.", "В душе нет горячей воды.", "لا يوجد ماء ساخن في الدش."),
        Phrase("Two bottles of water, please.", "İki şişe su lütfen.", "Zwei Flaschen Wasser, bitte.", "Две бутылки воды, пожалуйста.", "زجاجتان من الماء من فضلك."),
    ];

    /// <summary>Single words: the same meaning per language (several forms where a language inflects).</summary>
    private static readonly IReadOnlyList<IReadOnlyDictionary<string, string[]>> _words =
    [
        Word(["towel", "towels"], ["havlu", "havlular"], ["handtuch", "handtücher"], ["полотенце", "полотенца"], ["منشفة", "مناشف"]),
        Word(["pillow"], ["yastık"], ["kissen"], ["подушка", "подушку"], ["وسادة"]),
        Word(["blanket"], ["battaniye"], ["decke"], ["одеяло"], ["بطانية"]),
        Word(["water"], ["su"], ["wasser"], ["вода", "воды"], ["ماء"]),
        Word(["please"], ["lütfen"], ["bitte"], ["пожалуйста"], ["من فضلك"]),
        Word(["thanks"], ["teşekkürler"], ["danke"], ["спасибо"], ["شكرا"]),
        Word(["room"], ["oda", "odayı"], ["zimmer"], ["номер"], ["الغرفة"]),
        Word(["clean"], ["temizleyin", "temizlik"], ["reinigen"], ["уберите"], ["تنظيف"]),
        Word(["broken"], ["bozuk"], ["kaputt"], ["сломан", "сломано"], ["معطل"]),
        Word(["light"], ["ışık"], ["licht"], ["свет"], ["الضوء"]),
        Word(["shower"], ["duş"], ["dusche"], ["душ"], ["الدش"]),
        Word(["coffee"], ["kahve"], ["kaffee"], ["кофе"], ["قهوة"]),
        Word(["tea"], ["çay"], ["tee"], ["чай"], ["شاي"]),
        Word(["more"], ["daha"], ["mehr", "noch"], ["ещё", "еще"], ["المزيد"]),
        Word(["two"], ["iki"], ["zwei"], ["два", "две"], ["اثنان"]),
        Word(["hot"], ["sıcak"], ["warm", "heiß"], ["горячей", "горячая"], ["ساخن"]),
    ];

    private static readonly string[] _languages = ["en", "tr", "de", "ru", "ar"];

    public string Name => "Simulated";

    public bool IsSimulated => true;

    public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        if (sourceLanguage == targetLanguage || !_languages.Contains(targetLanguage, StringComparer.Ordinal))
        {
            return Task.FromResult(text);
        }

        var normalized = Normalize(text);
        var phrase = _phrases.FirstOrDefault(row => row.TryGetValue(sourceLanguage, out var candidate) && Normalize(candidate) == normalized);
        if (phrase is not null)
        {
            return Task.FromResult(phrase[targetLanguage]);
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(token => TranslateWord(token, sourceLanguage, targetLanguage));
        return Task.FromResult(string.Join(' ', words));
    }

    /// <summary>Scripted intents in five languages with real tool calls (<see cref="SimulatedConcierge"/>).</summary>
    public Task<AiTurnResult> CompleteAsync(AiTurnRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SimulatedConcierge.Complete(request));
    }

    private static string TranslateWord(string token, string source, string target)
    {
        var core = token.Trim(_punctuation);
        if (core.Length == 0)
        {
            return token;
        }

        var meaning = _words.FirstOrDefault(row => row.TryGetValue(source, out var forms) && forms.Contains(core.ToLower(CultureInfo.InvariantCulture), StringComparer.Ordinal));
        if (meaning is null)
        {
            return token;
        }

        var start = token.IndexOf(core, StringComparison.Ordinal);
        return string.Concat(token.AsSpan(0, start), meaning[target][0], token.AsSpan(start + core.Length));
    }

    private static readonly char[] _punctuation = ['.', ',', '!', '?', ';', ':', '؟', '،', '"', '\'', '(', ')'];

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text.ToLower(CultureInfo.InvariantCulture))
        {
            if (Array.IndexOf(_punctuation, character) < 0)
            {
                builder.Append(char.IsWhiteSpace(character) ? ' ' : character);
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static Dictionary<string, string> Phrase(string en, string tr, string de, string ru, string ar) =>
        new(StringComparer.Ordinal) { ["en"] = en, ["tr"] = tr, ["de"] = de, ["ru"] = ru, ["ar"] = ar };

    private static Dictionary<string, string[]> Word(string[] en, string[] tr, string[] de, string[] ru, string[] ar) =>
        new(StringComparer.Ordinal) { ["en"] = en, ["tr"] = tr, ["de"] = de, ["ru"] = ru, ["ar"] = ar };
}
