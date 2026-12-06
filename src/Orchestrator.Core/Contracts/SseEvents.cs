using System.Text.Json.Serialization;

namespace Orchestrator.Core.Contracts;

public static class SseEventTypes
{
    public const string Status = "status";
    public const string Token = "token";
    public const string Confirmation = "confirmation";
    public const string Done = "done";
    public const string Error = "error";
}

public sealed record StatusEventPayload(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("agent")] string Agent);

public sealed record TokenEventPayload(
    [property: JsonPropertyName("text")] string Text);

public sealed record DoneEventPayload(
    [property: JsonPropertyName("turn_id")] Guid TurnId,
    [property: JsonPropertyName("session_id")] Guid SessionId,
    [property: JsonPropertyName("remaining_quota")] int RemainingQuota,
    [property: JsonPropertyName("sources")] IReadOnlyList<string> Sources,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("hops")] int Hops,
    [property: JsonPropertyName("answer_source")] string AnswerSource,
    [property: JsonPropertyName("latency_ms")] long LatencyMs,
    [property: JsonPropertyName("answer")] string Answer,
    [property: JsonPropertyName("tool_calls")] IReadOnlyList<ToolCallSummary> ToolCalls,
    [property: JsonPropertyName("citations")] IReadOnlyList<CitationRef>? Citations = null);

public sealed record ErrorEventPayload(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);

/// <summary>Internal routing stream event before SSE framing.</summary>
public sealed record RoutingStreamEvent(string EventType, object Payload);

public sealed record FeedbackRequestBody(
    [property: JsonPropertyName("turn_id")] Guid TurnId,
    [property: JsonPropertyName("rating")] short? Rating,
    [property: JsonPropertyName("comment")] string? Comment,
    [property: JsonPropertyName("corrected_answer")] string? CorrectedAnswer,
    [property: JsonPropertyName("agent_name")] string? AgentName = null,
    [property: JsonPropertyName("answer_source")] string? AnswerSource = null);

public sealed record FeedbackEntry(
    Guid Id,
    Guid TurnId,
    string EmployeeId,
    short? Rating,
    string? Comment,
    string? CorrectedAnswer,
    DateTimeOffset CreatedAt);
