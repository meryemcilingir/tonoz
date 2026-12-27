using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.Concierge.Tools;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Concierge.Features;

internal static class ConciergeErrors
{
    public static readonly Error EntryNotFound = Error.NotFound("concierge.entry_not_found", "The entry was not found.");

    public static readonly Error EntryChanged = Error.Conflict("concierge.entry_changed", "The entry was changed by someone else. Reload and try again.");

    public static readonly Error SettingsChanged = Error.Conflict("concierge.settings_changed", "The settings were changed by someone else. Reload and try again.");

    public static readonly Error StayNotInHouse = Error.Unauthorized("guest.access_ended", "Your guest access has ended.");

    public static readonly Error InvocationNotFound = Error.NotFound("concierge.invocation_not_found", "This suggestion was not found.");

    public static readonly Error ProposalExpired = Error.BusinessRule("concierge.proposal_expired", "This suggestion has expired. Please ask again.");

    public static readonly Error ProposalClosed = Error.BusinessRule("concierge.proposal_closed", "This suggestion was already answered.");

    public static readonly Error ConversationNotFound = Error.NotFound("concierge.conversation_not_found", "The conversation was not found.");

    public static readonly Error ChatOff = Error.BusinessRule("concierge.chat_off", "The hotel's chat is not available right now.");
}

// ---------- SearchKnowledge (the get_hotel_info tool) ----------

/// <summary>An entry found for a question.</summary>
internal sealed record KnowledgeHit(Guid Id, string Language, string Title, string Body);

/// <summary>
/// A10, ADR-0033 §2: full-text search in the current property's active entries, one language after the other (the
/// guest's, the property's, English) until one has matches. The question's words are reduced to lexemes with the language's
/// configuration and matched with OR (a question has more words than an entry needs to share), each stem also as a prefix
/// without its last letter (inflected forms) ◆, ranked, top three.
/// </summary>
internal sealed record SearchKnowledge(string Query, IReadOnlyList<string> Languages) : IQuery<Result<IReadOnlyList<KnowledgeHit>>>
{
    public const int Limit = 3;

    /// <summary>
    /// Word starts that say nothing about what a guest asks in a hotel ("hotel", "room", "please", "time"…, five languages):
    /// with OR-ed lexemes they would match any entry that happens to contain them ("casino in the hotel" → the parking
    /// entry "under the hotel") ◆.
    /// </summary>
    private static readonly string[] _generic =
    [
        "hotel", "room", "guest", "please", "time", "nearby", "there",
        "otel", "oda", "misafir", "lütfen", "saat",
        "zimmer", "gast", "bitte", "uhr",
        "отел", "номер", "гост", "пожалуйст",
        "فندق", "الفندق", "غرف", "الغرف",
    ];

    /// <summary>
    /// Function words dropped as whole words: PostgreSQL's arabic configuration has no stop-word list, so "في" ("in") would
    /// match every entry that says "in the garden hall".
    /// </summary>
    private static readonly HashSet<string> _functionWords = new(StringComparer.Ordinal)
    {
        "في", "من", "إلى", "الى", "على", "عن", "مع", "هل", "ما", "ماذا", "متى", "أين", "اين", "كم", "يوجد", "هناك", "هذا", "هذه", "أو", "او", "و", "لا", "لكم", "لديكم",
    };

    private static readonly char[] _separators = [' ', ',', '.', '?', '!', ';', ':', '؟', '،', '(', ')', '"'];

    /// <summary>The question without its generic words (whole words starting with one of them).</summary>
    public static string WithoutGenericWords(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var words = query.Split(_separators, StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !_functionWords.Contains(word) && !_generic.Any(generic => word.StartsWith(generic, StringComparison.OrdinalIgnoreCase)));
        return string.Join(' ', words);
    }

    /// <summary>The fallback's stems: each word of four letters or more, cut to all but its last three letters (at least four).</summary>
    public static IReadOnlyList<string> Stems(string query) =>
        [.. Safety.EmergencyDetector.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Length >= 4)
            .Select(word => word[..Math.Max(4, word.Length - 3)])
            .Distinct(StringComparer.Ordinal)];

    /// <summary>How many of the stems start a word of <paramref name="text"/>.</summary>
    public static int Score(IReadOnlyList<string> stems, string text)
    {
        var words = Safety.EmergencyDetector.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return stems.Count(stem => words.Any(word => word.StartsWith(stem, StringComparison.Ordinal)));
    }
}

internal sealed class SearchKnowledgeHandler(ConciergeDbContext db, ITenantContext tenant) : IQueryHandler<SearchKnowledge, Result<IReadOnlyList<KnowledgeHit>>>
{
    public async Task<Result<IReadOnlyList<KnowledgeHit>>> HandleAsync(SearchKnowledge request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var tenantId = tenant.RequireTenantId().Value;
        var query = SearchKnowledge.WithoutGenericWords(request.Query);
        if (query.Length == 0)
        {
            return Array.Empty<KnowledgeHit>();
        }

        foreach (var language in request.Languages.Distinct(StringComparer.Ordinal))
        {
            if (!KnowledgeEntry.SearchConfigurations.TryGetValue(language, out var configuration))
            {
                continue;
            }

            // Lexemes of the question in the entry language's configuration, OR-ed, each also as a prefix without its last letter:
            // stemmers of agglutinative languages cut a word and its inflected form differently ("kahvaltı" / "kahvaltıda").
            // quote_literal keeps every lexeme a literal.
            var hits = await db.Database.SqlQuery<KnowledgeHit>($"""
                WITH lexemes AS (SELECT lexeme FROM unnest(to_tsvector(CAST({configuration} AS regconfig), {query}))),
                q AS (
                    SELECT to_tsquery('simple', nullif(array_to_string(array(
                        SELECT quote_literal(lexeme) FROM lexemes
                        UNION ALL
                        SELECT quote_literal(left(lexeme, -1)) || ':*' FROM lexemes WHERE length(lexeme) >= 5), ' | '), '')) AS query)
                SELECT e.id AS "Id", e.language AS "Language", e.title AS "Title", e.body AS "Body"
                FROM concierge.knowledge_entries e, q
                WHERE e.tenant_id = {tenantId} AND e.property_id = {propertyId.Value} AND e.language = {language} AND e.is_active
                  AND e.search_vector @@ q.query
                ORDER BY ts_rank(e.search_vector, q.query) DESC, e.title
                LIMIT {SearchKnowledge.Limit}
                """).ToListAsync(cancellationToken);
            if (hits.Count > 0)
            {
                return hits;
            }

            // A stemmer may cut a word and its inflected form differently, or the database's character classes may not know a
            // letter: the entries of this language are few, so their words are compared by stem in code as a fallback ◆.
            var entries = await db.Knowledge.AsNoTracking()
                .Where(entry => entry.PropertyId == propertyId && entry.Language == language && entry.IsActive)
                .Select(entry => new KnowledgeHit(entry.Id, entry.Language, entry.Title, entry.Body))
                .ToListAsync(cancellationToken);
            var stems = SearchKnowledge.Stems(query);
            var scored = entries
                .Select(entry => (Entry: entry, Score: SearchKnowledge.Score(stems, $"{entry.Title} {entry.Body}")))
                .Where(item => item.Score > 0)
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Entry.Title, StringComparer.Ordinal)
                .Take(SearchKnowledge.Limit)
                .Select(item => item.Entry)
                .ToList();
            if (scored.Count > 0)
            {
                return scored;
            }
        }

        return Array.Empty<KnowledgeHit>();
    }
}

// ---------- Staff: knowledge entries (concierge.configure) ----------

internal sealed record KnowledgeEntryResponse(Guid Id, string Language, string Title, string Body, bool IsActive, DateTimeOffset UpdatedAt, uint Version);

internal sealed record ListKnowledgeEntries : IQuery<Result<IReadOnlyList<KnowledgeEntryResponse>>>;

internal sealed class ListKnowledgeEntriesHandler(ConciergeDbContext db, ITenantContext tenant) : IQueryHandler<ListKnowledgeEntries, Result<IReadOnlyList<KnowledgeEntryResponse>>>
{
    public async Task<Result<IReadOnlyList<KnowledgeEntryResponse>>> HandleAsync(ListKnowledgeEntries request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var entries = await db.Knowledge.AsNoTracking().Where(entry => entry.PropertyId == propertyId).OrderBy(entry => entry.Language).ThenBy(entry => entry.Title).ToListAsync(cancellationToken);
        return entries.Select(KnowledgeViews.From).ToList();
    }
}

internal static class KnowledgeViews
{
    public static KnowledgeEntryResponse From(KnowledgeEntry entry) => new(entry.Id, entry.Language, entry.Title, entry.Body, entry.IsActive, entry.UpdatedAt, entry.RowVersion);
}

internal sealed record SaveKnowledgeEntry(Guid? Id, string Language, string Title, string Body, bool IsActive, uint? Version) : ICommand<Result<KnowledgeEntryResponse>>;

internal sealed class SaveKnowledgeEntryValidator : AbstractValidator<SaveKnowledgeEntry>
{
    public SaveKnowledgeEntryValidator()
    {
        RuleFor(request => request.Language).Must(language => KnowledgeEntry.SearchConfigurations.ContainsKey(language)).WithMessage("Choose one of the guest languages.");
        RuleFor(request => request.Title).NotEmpty().MaximumLength(KnowledgeEntry.TitleMaxLength);
        RuleFor(request => request.Body).NotEmpty().MaximumLength(KnowledgeEntry.BodyMaxLength);
        RuleFor(request => request.Version).NotNull().When(request => request.Id is not null);
    }
}

internal sealed class SaveKnowledgeEntryHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<SaveKnowledgeEntry, Result<KnowledgeEntryResponse>>
{
    public async Task<Result<KnowledgeEntryResponse>> HandleAsync(SaveKnowledgeEntry request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        KnowledgeEntry entry;
        if (request.Id is { } id)
        {
            var existing = await db.Knowledge.SingleOrDefaultAsync(candidate => candidate.Id == id && candidate.PropertyId == propertyId, cancellationToken);
            if (existing is null)
            {
                return ConciergeErrors.EntryNotFound;
            }

            if (existing.RowVersion != request.Version)
            {
                return ConciergeErrors.EntryChanged;
            }

            existing.Change(request.Language, request.Title, request.Body, request.IsActive, clock.UtcNow);
            entry = existing;
        }
        else
        {
            entry = KnowledgeEntry.Create(tenant.RequireTenantId(), propertyId, request.Language, request.Title, request.Body, clock.UtcNow);
            db.Knowledge.Add(entry);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConciergeErrors.EntryChanged;
        }

        return KnowledgeViews.From(entry);
    }
}

internal sealed record DeleteKnowledgeEntry(Guid Id) : ICommand<Result>;

internal sealed class DeleteKnowledgeEntryHandler(ConciergeDbContext db, ITenantContext tenant) : ICommandHandler<DeleteKnowledgeEntry, Result>
{
    public async Task<Result> HandleAsync(DeleteKnowledgeEntry request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var deleted = await db.Knowledge.Where(entry => entry.Id == request.Id && entry.PropertyId == propertyId).ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? ConciergeErrors.EntryNotFound : Result.Success();
    }
}

// ---------- Staff: settings (concierge.configure) ----------

internal sealed record ConciergeSettingsResponse(
    bool Enabled, IReadOnlyList<string> Tools, IReadOnlyList<string> DisabledTools, int MessagesPerDay, int ToolCallsPerHour, string ChatOrderDailyLimit, string Currency, string EmergencyNumber, uint? Version);

internal sealed record GetConciergeSettings : IQuery<Result<ConciergeSettingsResponse>>;

internal sealed class GetConciergeSettingsHandler(ConciergeDbContext db, ITenantContext tenant, ToolRegistry registry, PropertySetup.Contracts.IPropertySetupApi setup)
    : IQueryHandler<GetConciergeSettings, Result<ConciergeSettingsResponse>>
{
    public async Task<Result<ConciergeSettingsResponse>> HandleAsync(GetConciergeSettings request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var row = await db.Settings.AsNoTracking().SingleOrDefaultAsync(settings => settings.PropertyId == propertyId, cancellationToken);
        var settings = row ?? ConciergeSettings.Defaults(tenant.RequireTenantId(), propertyId);
        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency ?? "EUR";
        return SettingsViews.From(settings, registry, currency, row?.RowVersion);
    }
}

internal static class SettingsViews
{
    public static ConciergeSettingsResponse From(ConciergeSettings settings, ToolRegistry registry, string currency, uint? version) => new(
        settings.Enabled,
        [.. registry.All.Select(tool => tool.Spec.Name).Order(StringComparer.Ordinal)],
        settings.DisabledTools,
        settings.MessagesPerDay,
        settings.ToolCallsPerHour,
        settings.ChatOrderDailyLimit.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
        currency,
        settings.EmergencyNumber,
        version);
}

internal sealed record SetConciergeSettings(
    bool Enabled, IReadOnlyList<string> DisabledTools, int MessagesPerDay, int ToolCallsPerHour, decimal ChatOrderDailyLimit, string EmergencyNumber, uint? Version) : ICommand<Result<ConciergeSettingsResponse>>;

internal sealed class SetConciergeSettingsValidator : AbstractValidator<SetConciergeSettings>
{
    public SetConciergeSettingsValidator(ToolRegistry registry)
    {
        RuleFor(request => request.DisabledTools).NotNull();
        RuleForEach(request => request.DisabledTools).Must(name => registry.Find(name) is not null).WithMessage("Unknown tool.");
        RuleFor(request => request.MessagesPerDay).InclusiveBetween(1, 1000);
        RuleFor(request => request.ToolCallsPerHour).InclusiveBetween(1, 200);
        RuleFor(request => request.ChatOrderDailyLimit).InclusiveBetween(0m, 100_000m);
        RuleFor(request => request.EmergencyNumber).NotEmpty().MaximumLength(32).Matches(@"^[0-9+ ()\-]+$").WithMessage("Digits, spaces, +, - and brackets only.");
    }
}

internal sealed class SetConciergeSettingsHandler(ConciergeDbContext db, ITenantContext tenant, ToolRegistry registry, PropertySetup.Contracts.IPropertySetupApi setup, IClock clock)
    : ICommandHandler<SetConciergeSettings, Result<ConciergeSettingsResponse>>
{
    public async Task<Result<ConciergeSettingsResponse>> HandleAsync(SetConciergeSettings request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var row = await db.Settings.SingleOrDefaultAsync(settings => settings.PropertyId == propertyId, cancellationToken);
        if (row is null)
        {
            row = ConciergeSettings.Defaults(tenant.RequireTenantId(), propertyId);
            db.Settings.Add(row);
        }
        else if (row.RowVersion != request.Version)
        {
            return ConciergeErrors.SettingsChanged;
        }

        row.Change(request.Enabled, request.DisabledTools, request.MessagesPerDay, request.ToolCallsPerHour, decimal.Round(request.ChatOrderDailyLimit, 2), request.EmergencyNumber, clock.UtcNow);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return ConciergeErrors.SettingsChanged;
        }

        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency ?? "EUR";
        return SettingsViews.From(row, registry, currency, row.RowVersion);
    }
}
