using System.Globalization;
using System.Text.Json;
using HospitalityOS.Modules.Concierge.Safety;
using HospitalityOS.Modules.Concierge.Tools;

namespace HospitalityOS.Modules.Concierge.Ai;

/// <summary>
/// The simulated provider's side of a chat turn (ai-concierge.md §2, ADR-0033): deterministic intent matching on keywords in
/// EN, TR, DE, RU and AR → scripted replies and <b>real tool calls</b> with real arguments. It behaves like a cautious
/// model: hotel questions go to the knowledge base, orders to the menu first and then to an order proposal with the menu's
/// ids, everything with a side effect as a proposal. It never sees identifiers — only the redacted conversation and tool
/// results — so it cannot do more than a real model could.
/// </summary>
internal static class SimulatedConcierge
{
    private static readonly (string Intent, string[] Words)[] _intents =
    [
        ("handover", ["talk to reception", "speak to reception", "call reception", "a human", "real person", "speak to someone", "talk to someone", "resepsiyonla görüş", "resepsiyona bağla", "bir görevliyle", "yetkiliyle", "mit der rezeption sprechen", "mit einem menschen", "einen mitarbeiter", "соедините с ресепшен", "поговорить с администратором", "с человеком", "التحدث مع الاستقبال", "التحدث مع موظف"]),
        ("dnd", ["do not disturb", "don't disturb", "dnd", "rahatsız etmeyin", "rahatsız edilmek", "nicht stören", "bitte nicht stören", "не беспокоить", "عدم الإزعاج", "لا تزعجني"]),
        ("mur", ["make up my room", "make up the room", "clean my room", "clean the room", "service my room", "odamı temizle", "odayı temizle", "oda temizliği", "zimmer reinigen", "zimmer aufräumen", "уберите номер", "уборка номера", "убрать номер", "تنظيف الغرفة", "نظفوا الغرفة"]),
        ("late", ["late check-out", "late checkout", "late check out", "check out later", "leave later", "geç çıkış", "geç ayrıl", "später auschecken", "late-check-out", "später abreisen", "поздний выезд", "выехать позже", "تسجيل خروج متأخر", "مغادرة متأخرة"]),
        ("folio", ["bill", "folio", "balance", "how much do i owe", "my charges", "hesabım", "hesap", "fatura", "borcum", "rechnung", "kontostand", "счёт", "счет", "баланс", "فاتورة", "الحساب", "رصيد"]),
        ("towels", ["towel", "towels", "havlu", "handtuch", "handtücher", "полотенце", "полотенца", "منشفة", "مناشف"]),
        ("amenities", ["pillow", "blanket", "toothbrush", "shampoo", "slippers", "yastık", "battaniye", "diş fırçası", "şampuan", "terlik", "kissen", "decke", "zahnbürste", "hausschuhe", "подушк", "одеяло", "зубная щётка", "тапочки", "وسادة", "بطانية", "فرشاة أسنان", "شبشب"]),
        ("broken", ["broken", "not working", "doesn't work", "does not work", "leaking", "no hot water", "bozuk", "çalışmıyor", "akıtıyor", "sıcak su yok", "kaputt", "funktioniert nicht", "tropft", "kein warmes wasser", "сломан", "не работает", "течёт", "нет горячей воды", "معطل", "لا يعمل", "يسرب", "لا يوجد ماء ساخن"]),
        ("order", ["order", "i'd like", "i would like", "can i get", "could i get", "bring me", "hungry", "i want", "sipariş", "istiyorum", "getirir misiniz", "getirin", "acıktım", "bestellen", "ich möchte", "bringen sie", "hunger", "заказать", "хочу", "принесите", "голоден", "اطلب", "أريد", "أحضر", "جائع"]),
        ("menu", ["menu", "room service", "what can i eat", "food", "menü", "oda servisi", "yemek", "speisekarte", "zimmerservice", "essen", "меню", "обслуживание номеров", "еда", "قائمة الطعام", "خدمة الغرف", "طعام"]),
        ("affirm", ["yes", "yes please", "ok", "okay", "sure", "confirm", "evet", "tamam", "onaylıyorum", "ja", "ja bitte", "genau", "да", "хорошо", "نعم", "حسنا", "موافق"]),
        ("thanks", ["thank", "thanks", "teşekkür", "sağol", "danke", "спасибо", "شكرا", "شكرًا"]),
        ("greeting", ["hello", "hi", "hey", "good morning", "good evening", "merhaba", "selam", "günaydın", "iyi akşamlar", "hallo", "guten morgen", "guten abend", "привет", "здравствуйте", "добрый день", "مرحبا", "السلام عليكم", "صباح الخير"]),
    ];

    private static readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal)
    {
        ["a"] = 1,
        ["an"] = 1,
        ["one"] = 1,
        ["two"] = 2,
        ["three"] = 3,
        ["four"] = 4,
        ["five"] = 5,
        ["bir"] = 1,
        ["iki"] = 2,
        ["üç"] = 3,
        ["dört"] = 4,
        ["beş"] = 5,
        ["ein"] = 1,
        ["eine"] = 1,
        ["einen"] = 1,
        ["zwei"] = 2,
        ["drei"] = 3,
        ["vier"] = 4,
        ["fünf"] = 5,
        ["один"] = 1,
        ["одна"] = 1,
        ["одну"] = 1,
        ["два"] = 2,
        ["две"] = 2,
        ["три"] = 3,
        ["четыре"] = 4,
        ["пять"] = 5,
        ["واحد"] = 1,
        ["اثنان"] = 2,
        ["اثنين"] = 2,
        ["ثلاثة"] = 3,
        ["أربعة"] = 4,
        ["خمسة"] = 5,
    };

    /// <summary>Words guests use for a dish that the menu names differently (both sides normalized).</summary>
    private static readonly Dictionary<string, string> _synonyms = new(StringComparer.Ordinal)
    {
        ["coke"] = "cola",
        ["cokes"] = "cola",
        ["colas"] = "cola",
        ["kola"] = "cola",
        ["колу"] = "cola",
        ["кола"] = "cola",
        ["كولا"] = "cola",
        ["sandwiches"] = "sandwich",
        ["sandviç"] = "sandwich",
        ["сэндвич"] = "sandwich",
        ["ساندويتش"] = "sandwich",
        ["burgers"] = "burger",
        ["teas"] = "tea",
        ["juices"] = "juice",
    };

    public static AiTurnResult Complete(AiTurnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var language = request.Language;
        var input = request.Messages.Sum(message => message.Text.Length) / 4 + 50;
        var last = request.Messages[^1];
        var guest = request.Messages.LastOrDefault(message => message.Role == AiRole.Guest)?.Text ?? string.Empty;
        var allowed = request.Tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        return last.Role == AiRole.Tool
            ? AfterTool(last, guest, language, allowed, input)
            : First(guest, language, allowed, input);
    }

    private static AiTurnResult First(string text, string language, IReadOnlySet<string> allowed, int input)
    {
        var normalized = $" {EmergencyDetector.Normalize(text)} ";
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var intent = _intents.FirstOrDefault(entry => entry.Words.Any(word => Has(normalized, word))).Intent;
        return intent switch
        {
            "greeting" when words <= 4 => Reply(ConciergeTexts.Get(ConciergeTexts.Greeting, language), input),
            "thanks" when words <= 5 => Reply(ConciergeTexts.Get(ConciergeTexts.Thanks, language), input),

            // A3: "yes" in the chat is only a message — the card's Confirm is the one way to act.
            "affirm" when words <= 3 => Reply(ConciergeTexts.Get(ConciergeTexts.ConfirmBelow, language), input),
            "handover" => Call(ToolNames.Handover, new { reason = "guest asked for reception" }, allowed, input),
            "dnd" => Call(ToolNames.Privacy, new { state = "DoNotDisturb" }, allowed, input),
            "mur" => Call(ToolNames.Privacy, new { state = "MakeUpRoom" }, allowed, input),
            "late" => Call(ToolNames.LateCheckOut, new { time = Time(normalized) }, allowed, input),
            "folio" => Call(ToolNames.Folio, new { }, allowed, input),
            "towels" => Call(ToolNames.ServiceRequest, new { category = "Towels", description = text.Trim() }, allowed, input),
            "amenities" => Call(ToolNames.ServiceRequest, new { category = "Amenities", description = text.Trim() }, allowed, input),
            "broken" => Call(ToolNames.ServiceRequest, new { category = "MaintenanceIssue", description = text.Trim() }, allowed, input),
            "order" or "menu" => Call(ToolNames.Menu, new { query = text.Trim() }, allowed, input),
            _ => Call(ToolNames.HotelInfo, new { query = text.Trim() }, allowed, input),
        };
    }

    private static AiTurnResult AfterTool(AiMessage result, string guest, string language, IReadOnlySet<string> allowed, int input)
    {
        using var document = JsonDocument.Parse(result.Text);
        var root = document.RootElement;
        var status = root.TryGetProperty("status", out var value) ? value.GetString() : null;
        if (status == "proposed")
        {
            return Reply(ConciergeTexts.Get(ConciergeTexts.ConfirmBelow, language), input);
        }

        if (status == "rejected")
        {
            var code = root.GetProperty("code").GetString();
            return Reply(ConciergeTexts.Get(code is "dining.item_unavailable" or "dining.mixed_outlets" ? ConciergeTexts.NotOnMenu : ConciergeTexts.ActionFailed, language), input);
        }

        switch (result.ToolName)
        {
            case ToolNames.HotelInfo:
                {
                    var entry = root.GetProperty("entries").EnumerateArray().FirstOrDefault();
                    return entry.ValueKind == JsonValueKind.Object
                        ? Reply(ConciergeTexts.Get(ConciergeTexts.FromHotelInfo, language, entry.GetProperty("title").GetString()!, entry.GetProperty("text").GetString()!), input)
                        : Reply(ConciergeTexts.Get(ConciergeTexts.NotKnown, language), input);
                }

            case ToolNames.Folio:
                return root.GetProperty("available").GetBoolean()
                    ? Reply(ConciergeTexts.Get(ConciergeTexts.FolioBalance, language, root.GetProperty("balance").GetString()!, root.GetProperty("currency").GetString()!), input)
                    : Reply(ConciergeTexts.Get(ConciergeTexts.FolioUnavailable, language), input);

            case ToolNames.Menu:
                return AfterMenu(root, guest, language, allowed, input);

            default:
                return Reply(ConciergeTexts.Get(ConciergeTexts.ConfirmBelow, language), input);
        }
    }

    /// <summary>With an order intent and dishes named in the guest's words: propose them; otherwise list what the menu has.</summary>
    private static AiTurnResult AfterMenu(JsonElement menu, string guest, string language, IReadOnlySet<string> allowed, int input)
    {
        var items = menu.GetProperty("items").EnumerateArray()
            .Select(item => (Id: item.GetProperty("id").GetString()!, Name: item.GetProperty("name").GetString()!, Price: item.GetProperty("price").GetString()!, Available: item.GetProperty("available").GetBoolean()))
            .ToList();
        if (items.Count == 0)
        {
            return Reply(ConciergeTexts.Get(ConciergeTexts.MenuEmpty, language), input);
        }

        var tokens = Tokens(guest);
        var wanted = new List<object>();
        foreach (var item in items.Where(item => item.Available))
        {
            var nameTokens = Tokens(item.Name).Where(token => token.Length >= 3).ToList();
            if (nameTokens.Count == 0)
            {
                continue;
            }

            // Every significant word of the dish's name in the guest's message ("club sandwich" ← "a club sandwich please").
            var positions = nameTokens.Select(token => tokens.IndexOf(token)).ToList();
            if (positions.Any(position => position < 0))
            {
                continue;
            }

            var first = positions.Min();
            var quantity = first > 0 && _numbers.TryGetValue(tokens[first - 1], out var number) ? number
                : first > 0 && int.TryParse(tokens[first - 1], NumberStyles.None, CultureInfo.InvariantCulture, out var digits) && digits is > 0 and <= RoomServiceTool.MaxQuantity ? digits
                : 1;
            wanted.Add(new { menu_item_id = item.Id, quantity });
        }

        var ordering = _intents.First(entry => entry.Intent == "order").Words.Any(word => Has($" {EmergencyDetector.Normalize(guest)} ", word));
        if (wanted.Count > 0 && ordering)
        {
            return Call(ToolNames.RoomService, new { items = wanted }, allowed, input);
        }

        var list = string.Join(", ", items.Where(item => item.Available).Take(8).Select(item => $"{item.Name} ({item.Price})"));
        return Reply(ConciergeTexts.Get(ConciergeTexts.MenuIntro, language, list), input);
    }

    private static List<string> Tokens(string text) =>
        [.. EmergencyDetector.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(token => _synonyms.GetValueOrDefault(token, token))];

    private static bool Has(string normalized, string phrase)
    {
        var target = EmergencyDetector.Normalize(phrase);
        // Russian stems (подушк) and longer phrases match a word start; short words only whole.
        return target.Length >= 5 ? normalized.Contains($" {target}", StringComparison.Ordinal) : normalized.Contains($" {target} ", StringComparison.Ordinal);
    }

    /// <summary>A wished time such as "13:00" or "1 pm" in the message, as HH:mm; <see langword="null"/> when none.</summary>
    private static string? Time(string normalized)
    {
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < tokens.Length; index++)
        {
            if (int.TryParse(tokens[index], NumberStyles.None, CultureInfo.InvariantCulture, out var hour) && hour is >= 1 and <= 23)
            {
                var minutes = index + 1 < tokens.Length && tokens[index + 1].Length == 2 && int.TryParse(tokens[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var minute) && minute < 60 ? minute : 0;
                var pm = index + 1 < tokens.Length && tokens[index + 1] == "pm" || index + 2 < tokens.Length && tokens[index + 2] == "pm";
                return new TimeOnly(pm && hour < 12 ? hour + 12 : hour, minutes).ToString("HH:mm", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static AiTurnResult Reply(string text, int input) => AiTurnResult.Reply(text, input, text.Length / 4 + 1);

    private static AiTurnResult Call(string tool, object arguments, IReadOnlySet<string> allowed, int input)
    {
        // A tool the property switched off is never called: the guest is told to ask reception instead.
        if (!allowed.Contains(tool))
        {
            return new AiTurnResult(null, [new AiToolCall("call-1", ToolNames.Handover, "{}")], input, 10);
        }

        var json = JsonSerializer.Serialize(arguments, ToolArguments.Json);
        return new AiTurnResult(null, [new AiToolCall($"call-{tool}", tool, json)], input, json.Length / 4 + 5);
    }
}
