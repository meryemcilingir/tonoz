using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Concierge.Domain;

/// <summary>
/// One piece of hotel content the concierge may answer from (A10, ADR-0033 §2): a title and a body in one language, per
/// property. Searched with PostgreSQL full-text search: the stored column <c>search_vector</c> (not mapped; written by the
/// database from title and body in the entry language's text search configuration, migration <c>ConciergeChat</c>). Written by staff with
/// <c>concierge.configure</c>; tenant content, so the provider receives it as quoted data, never as instructions.
/// </summary>
internal sealed class KnowledgeEntry
{
    public const int TitleMaxLength = 120;
    public const int BodyMaxLength = 2000;

    /// <summary>The guest-app languages (frontend-architecture.md §7) and their PostgreSQL text search configurations.</summary>
    public static readonly IReadOnlyDictionary<string, string> SearchConfigurations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["en"] = "english",
        ["tr"] = "turkish",
        ["de"] = "german",
        ["ru"] = "russian",
        ["ar"] = "arabic",
    };

    private KnowledgeEntry()
    {
        Language = string.Empty;
        Title = string.Empty;
        Body = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string Language { get; private set; }

    public string Title { get; private set; }

    public string Body { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public static KnowledgeEntry Create(TenantId tenantId, PropertyId propertyId, string language, string title, string body, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        Language = language,
        Title = title.Trim(),
        Body = body.Trim(),
        IsActive = true,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void Change(string language, string title, string body, bool isActive, DateTimeOffset now)
    {
        Language = language;
        Title = title.Trim();
        Body = body.Trim();
        IsActive = isActive;
        UpdatedAt = now;
    }
}

/// <summary>
/// The concierge settings of a property (A2, A5, A11; ADR-0033 §8): whether the chat is on, tools the property switched
/// off, the limits and the emergency number. A property without a row uses <see cref="Defaults"/>.
/// </summary>
internal sealed class ConciergeSettings
{
    public const int DefaultMessagesPerDay = 50;
    public const int DefaultToolCallsPerHour = 20;
    public const decimal DefaultChatOrderDailyLimit = 150m;
    public const string DefaultEmergencyNumber = "112";

    private ConciergeSettings()
    {
        DisabledTools = [];
        EmergencyNumber = DefaultEmergencyNumber;
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public bool Enabled { get; private set; }

    /// <summary>Tool names the property does not allow (A2: the allowlist is every registered tool minus these).</summary>
    public List<string> DisabledTools { get; private set; }

    public int MessagesPerDay { get; private set; }

    public int ToolCallsPerHour { get; private set; }

    /// <summary>In the property currency: room-service orders through the chat above this per day go to reception (A5).</summary>
    public decimal ChatOrderDailyLimit { get; private set; }

    /// <summary>Shown with reception when a guest writes emergency words (A11).</summary>
    public string EmergencyNumber { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public static ConciergeSettings Defaults(TenantId tenantId, PropertyId propertyId) => new()
    {
        TenantId = tenantId,
        PropertyId = propertyId,
        Enabled = true,
        MessagesPerDay = DefaultMessagesPerDay,
        ToolCallsPerHour = DefaultToolCallsPerHour,
        ChatOrderDailyLimit = DefaultChatOrderDailyLimit,
        EmergencyNumber = DefaultEmergencyNumber,
    };

    public void Change(bool enabled, IEnumerable<string> disabledTools, int messagesPerDay, int toolCallsPerHour, decimal chatOrderDailyLimit, string emergencyNumber, DateTimeOffset now)
    {
        Enabled = enabled;
        DisabledTools = [.. disabledTools.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        MessagesPerDay = messagesPerDay;
        ToolCallsPerHour = toolCallsPerHour;
        ChatOrderDailyLimit = chatOrderDailyLimit;
        EmergencyNumber = emergencyNumber.Trim();
        UpdatedAt = now;
    }
}

/// <summary>
/// Tokens used per tenant, property, day and provider (A5 tenant cap, A7 metrics). One row per key, added to atomically
/// (<c>INSERT … ON CONFLICT DO UPDATE</c>).
/// </summary>
internal sealed class TokenUsage
{
    private TokenUsage()
    {
        Provider = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    /// <summary>The UTC date the tokens were used on (the tenant cap is per UTC day).</summary>
    public DateOnly Day { get; private set; }

    public string Provider { get; private set; }

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    public int Calls { get; private set; }
}
