using System.Text.Json;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Dining.Domain;

/// <summary>
/// A text in several languages (frontend-architecture.md §7: tenant content is stored multilingual, with fallback), stored
/// as <c>jsonb</c> <c>{"en": "…", "de": "…"}</c>.
/// </summary>
internal static class LocalizedText
{
    public const string FallbackLanguage = "en";

    public static readonly IReadOnlyList<string> Languages = ["en", "tr", "de", "ru", "ar"];

    public static string Serialize(IReadOnlyDictionary<string, string> texts) =>
        JsonSerializer.Serialize(texts.Where(entry => !string.IsNullOrWhiteSpace(entry.Value)).ToDictionary(entry => entry.Key, entry => entry.Value.Trim(), StringComparer.Ordinal));

    public static Dictionary<string, string> Parse(string? json) =>
        string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];

    /// <summary>The text in <paramref name="language"/>, else English, else the first one there is.</summary>
    public static string Resolve(string? json, string? language)
    {
        var texts = Parse(json);
        if (language is not null && texts.TryGetValue(language, out var own))
        {
            return own;
        }

        return texts.TryGetValue(FallbackLanguage, out var english) ? english : texts.Values.FirstOrDefault() ?? string.Empty;
    }
}

/// <summary>
/// Where food is ordered from (room service, bar…), owned by Dining (ADR-0027 §6). Orders not accepted within
/// <see cref="AcceptTimeoutMinutes"/> are rejected automatically and their stock returns.
/// </summary>
internal sealed class Outlet
{
    public const int DefaultAcceptTimeoutMinutes = 15;

    private Outlet()
    {
        Code = string.Empty;
        Name = "{}";
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string Code { get; private set; }

    /// <summary>Localised name (<see cref="LocalizedText"/>).</summary>
    public string Name { get; private set; }

    public int AcceptTimeoutMinutes { get; private set; }

    public bool IsActive { get; private set; }

    public static Outlet Create(TenantId tenantId, PropertyId propertyId, string code, string name, int acceptTimeoutMinutes, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        Code = code,
        Name = name,
        AcceptTimeoutMinutes = acceptTimeoutMinutes,
        IsActive = true,
    };
}

/// <summary>A section of an outlet's menu (Starters, Mains, Drinks…).</summary>
internal sealed class MenuSection
{
    private MenuSection()
    {
        Name = "{}";
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid OutletId { get; private set; }

    public string Name { get; private set; }

    public int SortOrder { get; private set; }

    public static MenuSection Create(TenantId tenantId, Guid outletId, string name, int sortOrder, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        OutletId = outletId,
        Name = name,
        SortOrder = sortOrder,
    };
}

/// <summary>Where a line is prepared: its kitchen ticket's station.</summary>
internal enum PrepStation
{
    Kitchen,
    Bar,
}

/// <summary>
/// A dish or drink: localised name and description, price, EU allergen codes (ADR-0027 §3), availability and an optional
/// stock item whose quantity is reserved when the item is ordered (D2).
/// </summary>
internal sealed class MenuItem
{
    public const int MaxAllergens = 14;

    private MenuItem()
    {
        Name = "{}";
        Description = "{}";
        Price = Money.Zero("EUR");
        Allergens = [];
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid OutletId { get; private set; }

    public Guid SectionId { get; private set; }

    public string Name { get; private set; }

    public string Description { get; private set; }

    public Money Price { get; private set; }

    /// <summary>Codes of <see cref="BuildingBlocks.Food.EuAllergens"/>.</summary>
    public string[] Allergens { get; private set; }

    public bool IsAvailable { get; private set; }

    public Guid? StockItemId { get; private set; }

    public PrepStation Station { get; private set; }

    public int SortOrder { get; private set; }

    public uint RowVersion { get; private set; }

    public static MenuItem Create(
        TenantId tenantId, Guid outletId, Guid sectionId, string name, string description, Money price, IEnumerable<string> allergens,
        Guid? stockItemId, PrepStation station, int sortOrder, DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            OutletId = outletId,
            SectionId = sectionId,
            Name = name,
            Description = description,
            Price = price,
            Allergens = [.. allergens.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            IsAvailable = true,
            StockItemId = stockItemId,
            Station = station,
            SortOrder = sortOrder,
        };

    public void SetAvailable(bool available) => IsAvailable = available;
}

/// <summary>
/// Simple stock (portions, bottles): reserved by an order at placement with one conditional update and returned on a
/// rejection or an early cancellation (D2, ADR-0027). A check constraint keeps the quantity at zero or above.
/// <see cref="LowSignalled"/> makes <c>stock-low</c> fire once per crossing of the threshold.
/// </summary>
internal sealed class StockItem
{
    private StockItem()
    {
        Name = string.Empty;
        Unit = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string Name { get; private set; }

    public string Unit { get; private set; }

    public int QuantityOnHand { get; private set; }

    public int LowThreshold { get; private set; }

    public bool LowSignalled { get; private set; }

    public static StockItem Create(TenantId tenantId, PropertyId propertyId, string name, string unit, int quantity, int lowThreshold, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        Name = name,
        Unit = unit,
        QuantityOnHand = quantity,
        LowThreshold = lowThreshold,
    };
}
