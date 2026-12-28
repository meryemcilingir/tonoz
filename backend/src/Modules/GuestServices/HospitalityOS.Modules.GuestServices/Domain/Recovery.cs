using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.GuestServices.Domain;

/// <summary>What makes a stay at risk (S4, owner 2026-12-27): each kind has a weight in the property's settings.</summary>
internal enum RecoverySignalKind
{
    /// <summary>A request of the stay passed its SLA.</summary>
    SlaBreach,

    /// <summary>A request of the stay was escalated (each level counts).</summary>
    Escalation,

    /// <summary>A second (or further) request of the same category within 24 hours.</summary>
    Repeat,

    /// <summary>A request still unresolved after the property's window (default 2 hours).</summary>
    Unresolved,

    /// <summary>A completed request was reopened.</summary>
    Reopen,

    /// <summary>The guest's text has negative words ("terrible", "rezalet", "unverschämt", "ужасно", "سيء جدا"…).</summary>
    NegativeWords,
}

/// <summary>
/// The recovery settings of a property (S4, S5; owner 2026-12-27): the window after which an open request counts as
/// unresolved, a weight per signal and the risk threshold. A property without a row uses <see cref="Defaults"/> ◆.
/// </summary>
internal sealed class RecoverySettings
{
    public const int DefaultUnresolvedHours = 2;
    public const int DefaultThreshold = 60;

    /// <summary>Default owner alert (owner, 2026-12-28): a GM's own credit above this amount (property currency) notifies the owner ◆.</summary>
    public const decimal DefaultOwnerAlertAmount = 500m;

    /// <summary>Signals older than this no longer count towards a stay's score.</summary>
    public static readonly TimeSpan ScoreWindow = TimeSpan.FromHours(24);

    public static readonly IReadOnlyDictionary<RecoverySignalKind, int> DefaultWeights = new Dictionary<RecoverySignalKind, int>
    {
        [RecoverySignalKind.SlaBreach] = 30,
        [RecoverySignalKind.Escalation] = 20,
        [RecoverySignalKind.Repeat] = 30,
        [RecoverySignalKind.Unresolved] = 20,
        [RecoverySignalKind.Reopen] = 25,
        [RecoverySignalKind.NegativeWords] = 25,
    };

    private RecoverySettings()
    {
        Weights = [];
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public int UnresolvedHours { get; private set; }

    public int Threshold { get; private set; }

    /// <summary>A general manager's own credit above the correction limit and above this amount also notifies the owner (property currency).</summary>
    public decimal OwnerAlertAmount { get; private set; }

    /// <summary>Weight per <see cref="RecoverySignalKind"/> name (jsonb); a missing kind uses its default.</summary>
    public Dictionary<string, int> Weights { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public int WeightOf(RecoverySignalKind kind) => Weights.TryGetValue(kind.ToString(), out var weight) ? weight : DefaultWeights[kind];

    public static RecoverySettings Defaults(TenantId tenantId, PropertyId propertyId) => new()
    {
        TenantId = tenantId,
        PropertyId = propertyId,
        UnresolvedHours = DefaultUnresolvedHours,
        Threshold = DefaultThreshold,
        OwnerAlertAmount = DefaultOwnerAlertAmount,
        Weights = DefaultWeights.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
    };

    public void Change(int unresolvedHours, int threshold, decimal ownerAlertAmount, IReadOnlyDictionary<string, int> weights, DateTimeOffset now)
    {
        UnresolvedHours = unresolvedHours;
        Threshold = threshold;
        OwnerAlertAmount = ownerAlertAmount;
        Weights = Enum.GetNames<RecoverySignalKind>().ToDictionary(name => name, name => weights.TryGetValue(name, out var weight) ? weight : WeightOf(Enum.Parse<RecoverySignalKind>(name)));
        UpdatedAt = now;
    }
}

/// <summary>
/// One recovery signal of a stay (S4): once per (request, kind, level) — the scan that finds it may run again and again
/// (unique key). Its weight is the property's at the time it was found.
/// </summary>
internal sealed class RecoverySignal
{
    private RecoverySignal()
    {
        Key = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid StayId { get; private set; }

    public Guid? RoomId { get; private set; }

    public Guid RequestId { get; private set; }

    public RecoverySignalKind Kind { get; private set; }

    /// <summary>The idempotency key: <c>{request}:{kind}[:{level}]</c>.</summary>
    public string Key { get; private set; }

    public int Weight { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset FoundAt { get; private set; }

    public static RecoverySignal Of(ServiceRequest request, RecoverySignalKind kind, string key, int weight, DateTimeOffset occurredAt, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = request.TenantId,
        PropertyId = request.PropertyId,
        StayId = request.StayId!.Value,
        RoomId = request.RoomId,
        RequestId = request.Id,
        Kind = kind,
        Key = key,
        Weight = weight,
        OccurredAt = occurredAt,
        FoundAt = now,
    };
}

internal enum RecoveryCaseStatus
{
    Open,
    Resolved,
}

/// <summary>
/// A stay whose risk passed the threshold (S5): <b>exactly one open case per stay</b> (a partial unique index); new
/// signals raise its score. The GM or front office manager logs what was done — notes, gestures, folio credits — and
/// resolves it.
/// </summary>
internal sealed class RecoveryCase
{
    public const int NoteMaxLength = 1000;

    private RecoveryCase()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid StayId { get; private set; }

    public Guid? RoomId { get; private set; }

    public RecoveryCaseStatus Status { get; private set; }

    public int Score { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset LastSignalAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? Resolution { get; private set; }

    public Guid? ResolvedBy { get; private set; }

    public uint RowVersion { get; private set; }

    public static RecoveryCase Open(TenantId tenantId, PropertyId propertyId, Guid stayId, Guid? roomId, int score, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        StayId = stayId,
        RoomId = roomId,
        Status = RecoveryCaseStatus.Open,
        Score = score,
        OpenedAt = now,
        LastSignalAt = now,
    };

    public void Rescore(int score, DateTimeOffset now)
    {
        Score = score;
        LastSignalAt = now;
    }

    public bool Resolve(string resolution, Guid by, DateTimeOffset now)
    {
        if (Status != RecoveryCaseStatus.Open)
        {
            return false;
        }

        Status = RecoveryCaseStatus.Resolved;
        Resolution = resolution.Trim();
        ResolvedBy = by;
        ResolvedAt = now;
        return true;
    }
}

internal enum RecoveryActionKind
{
    /// <summary>What was said or done, for the record.</summary>
    Note,

    /// <summary>A gesture without money (a complimentary dessert, flowers, an upgrade offered).</summary>
    Gesture,

    /// <summary>A credit on the guest's folio: a money operation (owner 2026-12-27): B6 limit, above it the GM approves.</summary>
    Credit,
}

internal enum CompensationStatus
{
    /// <summary>Not a credit (a note or a gesture).</summary>
    None,

    /// <summary>Within the limit (or by the GM): sent to Billing.</summary>
    Granted,

    /// <summary>Above the property's limit: waits for the GM.</summary>
    PendingApproval,

    Rejected,
}

/// <summary>One step of a recovery case: a note, a gesture or a folio credit, by whom and when. Insert-only, except a credit's decision.</summary>
internal sealed class RecoveryAction
{
    public const int TextMaxLength = 500;

    private RecoveryAction()
    {
        Text = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid CaseId { get; private set; }

    public RecoveryActionKind Kind { get; private set; }

    public string Text { get; private set; }

    /// <summary>A credit's amount, <c>decimal(19,4)</c> with its currency (always together).</summary>
    public decimal? Amount { get; private set; }

    public string? Currency { get; private set; }

    public CompensationStatus Status { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? DecidedBy { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public static RecoveryAction Record(RecoveryCase recoveryCase, RecoveryActionKind kind, string text, Money? amount, CompensationStatus status, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = recoveryCase.TenantId,
        PropertyId = recoveryCase.PropertyId,
        CaseId = recoveryCase.Id,
        Kind = kind,
        Text = text.Trim(),
        Amount = amount?.Amount,
        Currency = amount?.Currency,
        Status = status,
        CreatedBy = by,
        CreatedAt = now,
        DecidedBy = status == CompensationStatus.Granted ? by : null,
        DecidedAt = status == CompensationStatus.Granted ? now : null,
    };

    public bool Decide(bool approve, Guid by, DateTimeOffset now)
    {
        if (Status != CompensationStatus.PendingApproval)
        {
            return false;
        }

        Status = approve ? CompensationStatus.Granted : CompensationStatus.Rejected;
        DecidedBy = by;
        DecidedAt = now;
        return true;
    }
}
