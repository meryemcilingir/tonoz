using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Concierge.Domain;

/// <summary>
/// A stay's chat with the concierge (task 4.1, ADR-0033): one per stay, created with the first message. Owns no business
/// data — the stay, room and guest live in their modules; this row only ties the messages and tool invocations together.
/// </summary>
internal sealed class Conversation
{
    private Conversation()
    {
        Language = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    /// <summary>From the guest's session (A1), never from a message.</summary>
    public Guid StayId { get; private set; }

    /// <summary>The stay's reservation: the guest's erasure (A12, <c>guests.guest-data-erased</c>) names reservations.</summary>
    public Guid ReservationId { get; private set; }

    /// <summary>The language the guest last wrote in (the guest app's language).</summary>
    public string Language { get; private set; }

    /// <summary>The stay's room number when the chat started (the manager log and the timeline; task 4.6).</summary>
    public string? RoomNumber { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastMessageAt { get; private set; }

    public static Conversation Start(TenantId tenantId, PropertyId propertyId, Guid stayId, Guid reservationId, string? roomNumber, string language, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        StayId = stayId,
        ReservationId = reservationId,
        RoomNumber = roomNumber,
        Language = language,
        CreatedAt = now,
        LastMessageAt = now,
    };

    public void Touch(string language, DateTimeOffset now)
    {
        Language = language;
        LastMessageAt = now;
    }
}

internal enum MessageRole
{
    Guest,
    Assistant,
}

/// <summary>What an assistant message is, so the guest app can show it the right way (and tests can assert on it).</summary>
internal enum MessageKind
{
    /// <summary>A normal message (the guest's words, or an answer).</summary>
    Text,

    /// <summary>A10: nothing in the knowledge base, menu or folio answered it — "I don't know", reception offered.</summary>
    NotKnown,

    /// <summary>A11: emergency words; the AI was bypassed, the emergency number and reception shown, staff alerted.</summary>
    Emergency,

    /// <summary>A5: a limit was reached; "please contact reception".</summary>
    LimitReached,

    /// <summary>The provider failed or timed out; nothing was done.</summary>
    Unavailable,
}

/// <summary>
/// One chat message (A7, A12). <see cref="Text"/> is what the guest wrote or what the guest was shown; <see cref="RedactedText"/>
/// is the same with personal data replaced (A6) — the provider's history and the manager log use only that. Deleted after
/// 30 days and on the guest's erasure (A12).
/// </summary>
internal sealed class ChatMessage
{
    public const int TextMaxLength = 2000;

    /// <summary>The longest message a guest may send (the rest of the text budget is for answers).</summary>
    public const int GuestTextMaxLength = 1000;

    private ChatMessage()
    {
        Text = string.Empty;
        RedactedText = string.Empty;
        Language = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid ConversationId { get; private set; }

    public MessageRole Role { get; private set; }

    public MessageKind Kind { get; private set; }

    public string Text { get; private set; }

    public string RedactedText { get; private set; }

    public string Language { get; private set; }

    /// <summary>The provider that wrote an assistant message (<c>Simulated</c>, <c>Gemini</c>); <see langword="null"/> for the guest's and for fixed texts.</summary>
    public string? Provider { get; private set; }

    public bool Simulated { get; private set; }

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    /// <summary>How long the provider took for this reply, all steps together (A7, task 4.6); 0 for fixed texts.</summary>
    public int ProviderMilliseconds { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Timed(int milliseconds) => ProviderMilliseconds = milliseconds;

    public static ChatMessage FromGuest(Conversation conversation, string text, string redacted, string language, DateTimeOffset now) =>
        Create(conversation, MessageRole.Guest, MessageKind.Text, text, redacted, language, null, false, 0, 0, now);

    public static ChatMessage FromAssistant(
        Conversation conversation, MessageKind kind, string text, string redacted, string language, string? provider, bool simulated, int inputTokens, int outputTokens, DateTimeOffset now) =>
        Create(conversation, MessageRole.Assistant, kind, text, redacted, language, provider, simulated, inputTokens, outputTokens, now);

    private static ChatMessage Create(
        Conversation conversation, MessageRole role, MessageKind kind, string text, string redacted, string language, string? provider, bool simulated, int inputTokens, int outputTokens, DateTimeOffset now) => new()
        {
            // A message written in the same instant as the previous one still sorts after it (uuid v7 counter).
            Id = Guid.CreateVersion7(now),
            TenantId = conversation.TenantId,
            PropertyId = conversation.PropertyId,
            ConversationId = conversation.Id,
            Role = role,
            Kind = kind,
            Text = Truncate(text),
            RedactedText = Truncate(redacted),
            Language = language,
            Provider = provider,
            Simulated = simulated,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            CreatedAt = now,
        };

    private static string Truncate(string text) => text.Length <= TextMaxLength ? text : text[..TextMaxLength];
}

/// <summary>
/// The lifecycle of a tool call (A3, A7). A read-only tool is <see cref="Executed"/> at once. A tool with a side effect is
/// <see cref="Proposed"/> until the guest taps Confirm (→ <see cref="Confirmed"/> → <see cref="Executed"/>/<see cref="Failed"/>),
/// Cancel (<see cref="Cancelled"/>), or 10 minutes pass (<see cref="Expired"/>). <see cref="Rejected"/>: the call never became
/// a proposal (unknown tool, invalid arguments, a tool the property switched off, a limit). <see cref="AwaitingReception"/>:
/// confirmed by the guest, but above a limit (A5) — reception decides.
/// </summary>
internal enum InvocationStatus
{
    Proposed,
    Confirmed,
    Executed,
    Failed,
    Cancelled,
    Expired,
    Rejected,
    AwaitingReception,
}

/// <summary>
/// One tool call of the provider and what became of it (A2–A4, A7). <see cref="Arguments"/> are the checked business
/// arguments; <see cref="Details"/> is what the server computed for the confirmation card (items, prices, total, room) —
/// the guest confirms this, never the model's text. The stay comes from the session (A1); the execution's idempotency key
/// is <see cref="IdempotencyKey"/> (A4).
/// </summary>
internal sealed class ToolInvocation
{
    public static readonly TimeSpan ProposalLifetime = TimeSpan.FromMinutes(10);

    private ToolInvocation()
    {
        Tool = string.Empty;
        Arguments = "{}";
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid StayId { get; private set; }

    /// <summary>The assistant message of the turn that made this call (set when the turn is saved).</summary>
    public Guid? MessageId { get; private set; }

    public string Tool { get; private set; }

    public InvocationStatus Status { get; private set; }

    /// <summary>JSON; the business arguments after the tool's own checks.</summary>
    public string Arguments { get; private set; }

    /// <summary>JSON shown on the confirmation card; <see langword="null"/> for read-only tools and rejections.</summary>
    public string? Details { get; private set; }

    /// <summary>JSON outcome of an execution (e.g. the order's id and ETA); never personal data.</summary>
    public string? Result { get; private set; }

    /// <summary>Why it was rejected or failed (a code such as <c>dining.item_unavailable</c>, <c>unknown_tool</c>).</summary>
    public string? FailureCode { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public DateTimeOffset? ExecutedAt { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>A4: <c>concierge:{conversationId}:{toolInvocationId}</c>.</summary>
    public string IdempotencyKey => $"concierge:{ConversationId:N}:{Id:N}";

    public bool IsPending(DateTimeOffset now) => Status == InvocationStatus.Proposed && ExpiresAt > now;

    public void AttachTo(Guid messageId) => MessageId = messageId;

    /// <summary>A3: the guest tapped Confirm in time. <see langword="false"/> when the proposal is no longer open.</summary>
    public bool Confirm(DateTimeOffset now)
    {
        if (!IsPending(now))
        {
            return false;
        }

        Status = InvocationStatus.Confirmed;
        DecidedAt = now;
        return true;
    }

    /// <summary>A5: confirmed by the guest, but above the stay's daily amount for chat orders — reception decides.</summary>
    public bool AwaitReception(DateTimeOffset now)
    {
        if (!IsPending(now))
        {
            return false;
        }

        Status = InvocationStatus.AwaitingReception;
        DecidedAt = now;
        return true;
    }

    /// <summary>Reception approved a proposal that was waiting for it (A5): it runs like a confirmed one.</summary>
    public bool Approve(DateTimeOffset now)
    {
        if (Status != InvocationStatus.AwaitingReception)
        {
            return false;
        }

        Status = InvocationStatus.Confirmed;
        DecidedAt = now;
        return true;
    }

    public bool Cancel(DateTimeOffset now)
    {
        if (Status is not (InvocationStatus.Proposed or InvocationStatus.AwaitingReception) || (Status == InvocationStatus.Proposed && !IsPending(now)))
        {
            return false;
        }

        Status = InvocationStatus.Cancelled;
        DecidedAt = now;
        return true;
    }

    /// <summary>The 10 minutes passed without an answer (the expiry job; a pending proposal past them already reads expired).</summary>
    public bool Expire(DateTimeOffset now)
    {
        if (Status != InvocationStatus.Proposed || ExpiresAt > now)
        {
            return false;
        }

        Status = InvocationStatus.Expired;
        DecidedAt = now;
        return true;
    }

    public void Executed(string result, DateTimeOffset now)
    {
        Status = InvocationStatus.Executed;
        Result = result;
        ExecutedAt = now;
    }

    public void Failed(string code, DateTimeOffset now)
    {
        Status = InvocationStatus.Failed;
        FailureCode = code;
        ExecutedAt = now;
    }

    public static ToolInvocation ReadOnly(Conversation conversation, string tool, string arguments, string? result, DateTimeOffset now)
    {
        var invocation = Create(conversation, tool, InvocationStatus.Executed, arguments, null, result, null, now);
        invocation.ExecutedAt = now;
        return invocation;
    }

    public static ToolInvocation Propose(Conversation conversation, string tool, string arguments, string details, DateTimeOffset now)
    {
        var invocation = Create(conversation, tool, InvocationStatus.Proposed, arguments, details, null, null, now);
        invocation.ExpiresAt = now + ProposalLifetime;
        return invocation;
    }

    public static ToolInvocation Reject(Conversation conversation, string tool, string arguments, string code, DateTimeOffset now) =>
        Create(conversation, tool, InvocationStatus.Rejected, arguments, null, null, code, now);

    private static ToolInvocation Create(
        Conversation conversation, string tool, InvocationStatus status, string arguments, string? details, string? result, string? failure, DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = conversation.TenantId,
            PropertyId = conversation.PropertyId,
            ConversationId = conversation.Id,
            StayId = conversation.StayId,
            Tool = tool,
            Status = status,
            Arguments = arguments,
            Details = details,
            Result = result,
            FailureCode = failure,
            CreatedAt = now,
        };
}
