namespace Orchestrator.Core.Sessions;

public sealed record ChatTurn(string Role, string Content, DateTimeOffset At);

public sealed record ConversationSession(
    Guid SessionId,
    string EmployeeId,
    IReadOnlyList<ChatTurn> Turns,
    DateTimeOffset UpdatedAt,
    string? ActiveAgentName = null,
    /// <summary>Original user message waiting for ticket-vs-knowledge clarification.</summary>
    string? PendingIntentMessage = null,
    /// <summary>Per-agent upstream conversation ids (e.g. RAGER sessionId for knowledge).</summary>
    IReadOnlyDictionary<string, string>? AgentSessionIds = null);

public sealed record PendingAction(
    string AgentName,
    string ActionId,
    string DraftSummary,
    DateTimeOffset CreatedAt);
