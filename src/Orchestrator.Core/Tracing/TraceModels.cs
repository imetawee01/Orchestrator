namespace Orchestrator.Core.Tracing;

public sealed record ToolCallTrace(
    int Seq,
    string AgentName,
    string? RequestText,
    string? ConfirmedActionId,
    string Status,
    string? ActionId,
    int? LatencyMs);

public sealed record TurnTrace(
    Guid TurnId,
    Guid SessionId,
    string EmployeeId,
    IReadOnlyList<string> EmployeeRoles,
    string? MessageMasked,
    string? Answer,
    string Outcome,
    bool IsConfirmation,
    int Hops,
    int? LatencyMs,
    int? PromptTokens,
    int? CompletionTokens,
    string? RouterModel,
    int ConfigVersion,
    int PromptVersion,
    IReadOnlyList<ToolCallTrace> ToolCalls);

public interface ITraceWriter
{
    /// <summary>
    /// Enqueues a turn for async persistence. Returns false if the channel is full (trace dropped).
    /// </summary>
    bool TryEnqueue(TurnTrace trace);

    long DroppedCount { get; }
}
