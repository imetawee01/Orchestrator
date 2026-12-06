using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orchestrator.Core.Contracts;

public sealed record AgentRequest(
    [property: JsonPropertyName("request")] string Request,
    [property: JsonPropertyName("confirmed_action_id")] string? ConfirmedActionId,
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("turn_id")] string TurnId,
    [property: JsonPropertyName("locale")] string Locale,
    /// <summary>Upstream agent conversation id (e.g. RAGER sessionId), when continuing a chat.</summary>
    [property: JsonPropertyName("agent_session_id")] string? AgentSessionId = null,
    /// <summary>End-user email when known (API key X-User-Email or login employee id that is an email).</summary>
    [property: JsonPropertyName("requester_email")] string? RequesterEmail = null,
    [property: JsonPropertyName("requester_display_name")] string? RequesterDisplayName = null,
    [property: JsonPropertyName("requester_external_id")] string? RequesterExternalId = null);

public sealed record CitationRef(
    [property: JsonPropertyName("document_id")] string? DocumentId,
    [property: JsonPropertyName("file_name")] string? FileName,
    [property: JsonPropertyName("chunk_index")] int? ChunkIndex,
    [property: JsonPropertyName("snippet")] string? Snippet,
    [property: JsonPropertyName("score")] double? Score);

public sealed record AgentResponse(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("answer")] string? Answer,
    [property: JsonPropertyName("sources")] IReadOnlyList<string>? Sources,
    [property: JsonPropertyName("action_id")] string? ActionId,
    [property: JsonPropertyName("draft_summary")] string? DraftSummary,
    /// <summary>Upstream agent conversation id returned by the agent (e.g. RAGER sessionId).</summary>
    [property: JsonPropertyName("agent_session_id")] string? AgentSessionId = null,
    [property: JsonPropertyName("citations")] IReadOnlyList<CitationRef>? Citations = null)
{
    public static readonly HashSet<string> ValidStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentStatuses.Done,
        AgentStatuses.NeedsConfirmation,
        AgentStatuses.NeedsInfo,
        AgentStatuses.Error
    };

    public bool IsValidStatus => ValidStatuses.Contains(Status);

    public static AgentResponse Error(string message) =>
        new(AgentStatuses.Error, message, null, null, null);

    public static AgentResponse? TryParse(string json, out string? error)
    {
        error = null;
        try
        {
            var response = JsonSerializer.Deserialize<AgentResponse>(json, JsonOptions);
            if (response is null)
            {
                error = "Agent response deserialized to null.";
                return null;
            }

            if (string.IsNullOrWhiteSpace(response.Status) || !response.IsValidStatus)
            {
                // Fall through to flexible parse for answer-only payloads.
                return TryParseFlexible(json, out error);
            }

            return response;
        }
        catch (JsonException)
        {
            return TryParseFlexible(json, out error);
        }
    }

    /// <summary>
    /// Accepts the strict agent contract plus common real-world shapes that only return an answer.
    /// </summary>
    public static AgentResponse? TryParseFlexible(string json, out string? error)
    {
        error = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var s) ? s.GetString() : null;
            var answer = ReadString(root, "answer", "reply", "message", "content", "text", "result");

            var agentSessionId = ReadString(root, "sessionId", "session_id", "agent_session_id", "conversationId");
            var sources = ReadSources(root);
            var citations = ReadCitations(root);

            if (string.IsNullOrWhiteSpace(status))
            {
                if (!string.IsNullOrWhiteSpace(answer))
                    return new AgentResponse(AgentStatuses.Done, answer, sources, null, null, agentSessionId, citations);

                error = "Missing status and answer.";
                return null;
            }

            if (!ValidStatuses.Contains(status) &&
                !string.Equals(status, AgentStatuses.Timeout, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(status, AgentStatuses.CircuitOpen, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(status, AgentStatuses.Blocked, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(answer))
                    status = AgentStatuses.Done;
                else
                {
                    error = $"Invalid agent status '{status}'.";
                    return null;
                }
            }

            var actionId = ReadString(root, "action_id");
            var draft = ReadString(root, "draft_summary");
            return new AgentResponse(status!, answer, sources, actionId, draft, agentSessionId, citations);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static string? ReadString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String)
            {
                var value = el.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
        }

        return null;
    }

    private static IReadOnlyList<string>? ReadSources(JsonElement root)
    {
        var list = new List<string>();

        if (root.TryGetProperty("sources", out var src) && src.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in src.EnumerateArray())
            {
                var value = x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString();
                if (value.Length > 0)
                    list.Add(value);
            }
        }

        // RAGER / AllApIS citations → flat source labels
        foreach (var cite in ReadCitations(root) ?? [])
        {
            string? label = null;
            if (!string.IsNullOrWhiteSpace(cite.FileName))
                label = cite.ChunkIndex is null ? cite.FileName : $"{cite.FileName}#{cite.ChunkIndex}";
            else if (!string.IsNullOrWhiteSpace(cite.DocumentId))
                label = cite.DocumentId;

            if (!string.IsNullOrWhiteSpace(label) &&
                !list.Contains(label, StringComparer.OrdinalIgnoreCase))
                list.Add(label);
        }

        return list.Count == 0 ? null : list;
    }

    private static IReadOnlyList<CitationRef>? ReadCitations(JsonElement root)
    {
        if (!root.TryGetProperty("citations", out var cites) || cites.ValueKind != JsonValueKind.Array)
            return null;

        var list = new List<CitationRef>();
        foreach (var c in cites.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object)
                continue;

            var fileName = c.TryGetProperty("fileName", out var fn) ? fn.GetString() : null;
            var documentId = c.TryGetProperty("documentId", out var di) ? di.GetString() : null;
            int? chunkIndex = c.TryGetProperty("chunkIndex", out var ci) && ci.ValueKind == JsonValueKind.Number
                ? ci.TryGetInt32(out var n) ? n : null
                : null;
            var snippet = c.TryGetProperty("snippet", out var sn) ? sn.GetString() : null;
            double? score = c.TryGetProperty("score", out var sc) && sc.ValueKind == JsonValueKind.Number
                ? sc.GetDouble()
                : null;

            if (string.IsNullOrWhiteSpace(fileName) &&
                string.IsNullOrWhiteSpace(documentId) &&
                string.IsNullOrWhiteSpace(snippet))
                continue;

            list.Add(new CitationRef(documentId, fileName, chunkIndex, snippet, score));
        }

        return list.Count == 0 ? null : list;
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

public static class AgentStatuses
{
    public const string Done = "done";
    public const string NeedsConfirmation = "needs_confirmation";
    public const string NeedsInfo = "needs_info";
    public const string Error = "error";
    public const string Timeout = "timeout";
    public const string CircuitOpen = "circuit_open";
    public const string Blocked = "blocked";
}

public sealed record ChatRequestBody(
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("session_id")] Guid? SessionId,
    [property: JsonPropertyName("locale")] string? Locale);

public sealed record ChatResponseBody(
    [property: JsonPropertyName("turn_id")] Guid TurnId,
    [property: JsonPropertyName("session_id")] Guid SessionId,
    [property: JsonPropertyName("answer")] string Answer,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("remaining_quota")] int RemainingQuota,
    [property: JsonPropertyName("sources")] IReadOnlyList<string> Sources,
    [property: JsonPropertyName("confirmation")] ConfirmationPayload? Confirmation,
    [property: JsonPropertyName("hops")] int Hops,
    [property: JsonPropertyName("answer_source")] string AnswerSource,
    [property: JsonPropertyName("latency_ms")] long LatencyMs,
    [property: JsonPropertyName("tool_calls")] IReadOnlyList<ToolCallSummary> ToolCalls,
    [property: JsonPropertyName("citations")] IReadOnlyList<CitationRef>? Citations = null);

public sealed record ToolCallSummary(
    [property: JsonPropertyName("seq")] int Seq,
    [property: JsonPropertyName("agent")] string Agent,
    [property: JsonPropertyName("request")] string? Request,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("latency_ms")] int? LatencyMs);

public sealed record ConfirmationPayload(
    [property: JsonPropertyName("action_id")] string ActionId,
    [property: JsonPropertyName("agent")] string Agent,
    [property: JsonPropertyName("draft_summary")] string DraftSummary);

public static class TurnOutcomes
{
    public const string Answered = "answered";
    public const string NeedsConfirmation = "needs_confirmation";
    public const string NeedsInfo = "needs_info";
    public const string OutOfScope = "out_of_scope";
    public const string Error = "error";
    public const string HopLimit = "hop_limit";
    public const string QuotaExceeded = "quota_exceeded";
}
