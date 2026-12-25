namespace HospitalityOS.BuildingBlocks.Food;

/// <summary>
/// The 14 allergens of Regulation (EU) No 1169/2011, Annex II, as codes shared by Dining (menu items) and Guests (food
/// allergies), plus <see cref="Other"/> for anything outside the list (kiwi) — always stored with its text (ADR-0027).
/// The names (en, tr, de, ru, ar) serve only to recognise an old, uncoded allergy text as a hint; screens translate the
/// codes themselves.
/// </summary>
public static class EuAllergens
{
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> Codes =
    [
        "Gluten", "Crustaceans", "Eggs", "Fish", "Peanuts", "Soybeans", "Milk", "Nuts", "Celery", "Mustard", "Sesame",
        "Sulphites", "Lupin", "Molluscs",
    ];

    private static readonly Dictionary<string, string[]> _names = new(StringComparer.Ordinal)
    {
        ["Gluten"] = ["gluten", "cereals containing gluten", "glüten", "глютен", "غلوتين", "الغلوتين"],
        ["Crustaceans"] = ["crustaceans", "kabuklu deniz ürünleri", "krebstiere", "ракообразные", "قشريات", "القشريات"],
        ["Eggs"] = ["eggs", "egg", "yumurta", "eier", "ei", "яйца", "بيض", "البيض"],
        ["Fish"] = ["fish", "balık", "fisch", "рыба", "سمك", "السمك"],
        ["Peanuts"] = ["peanuts", "peanut", "yer fıstığı", "erdnüsse", "erdnuss", "арахис", "فول سوداني", "الفول السوداني"],
        ["Soybeans"] = ["soybeans", "soy", "soya", "soja", "соя", "صويا", "الصويا"],
        ["Milk"] = ["milk", "lactose", "süt", "laktoz", "milch", "laktose", "молоко", "лактоза", "حليب", "الحليب"],
        ["Nuts"] = ["nuts", "tree nuts", "sert kabuklu yemişler", "kuruyemiş", "schalenfrüchte", "nüsse", "орехи", "مكسرات", "المكسرات"],
        ["Celery"] = ["celery", "kereviz", "sellerie", "сельдерей", "كرفس", "الكرفس"],
        ["Mustard"] = ["mustard", "hardal", "senf", "горчица", "خردل", "الخردل"],
        ["Sesame"] = ["sesame", "susam", "sesam", "кунжут", "سمسم", "السمسم"],
        ["Sulphites"] = ["sulphites", "sulfites", "sulphur dioxide", "sülfitler", "sulfite", "сульфиты", "كبريتيت", "الكبريتيت"],
        ["Lupin"] = ["lupin", "acı bakla", "lupine", "люпин", "ترمس", "الترمس"],
        ["Molluscs"] = ["molluscs", "mollusks", "yumuşakçalar", "weichtiere", "моллюски", "رخويات", "الرخويات"],
    };

    /// <summary>One of the 14 codes (not <see cref="Other"/>).</summary>
    public static bool IsCode(string? value) => value is not null && Codes.Contains(value, StringComparer.Ordinal);

    /// <summary>One of the 14 codes or <see cref="Other"/>.</summary>
    public static bool IsCodeOrOther(string? value) => value == Other || IsCode(value);

    /// <summary>
    /// The code whose name equals the whole text (case-insensitive, trimmed) in one of the five languages, else
    /// <see langword="null"/>. A hint for old, uncoded records only — never a statement that something is safe.
    /// </summary>
    public static string? FromName(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var wanted = text.Trim().ToLowerInvariant();
        return _names.FirstOrDefault(entry => entry.Value.Contains(wanted, StringComparer.Ordinal)).Key;
    }
}
