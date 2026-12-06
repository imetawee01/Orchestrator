using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;

namespace Orchestrator.Core.Observability;

/// <summary>
/// Custom meters for the orchestrator (OpenTelemetry / Prometheus via MeterProvider).
/// Meter name: <c>EmployeeAssistant.Orchestrator</c>.
/// </summary>
public sealed class OrchestratorMetrics : IDisposable
{
    public const string MeterName = "EmployeeAssistant.Orchestrator";

    private readonly Meter _meter;
    private readonly Counter<long> _requests;
    private readonly Histogram<double> _requestLatencyMs;
    private readonly Histogram<double> _ttftMs;
    private readonly Histogram<double> _agentLatencyMs;
    private readonly Counter<long> _toolCalls;
    private readonly Counter<long> _quotaRejections;
    private readonly Counter<long> _inFlightRejections;
    private readonly Counter<long> _llmPromptTokens;
    private readonly Counter<long> _llmCompletionTokens;
    private readonly ConcurrentDictionary<string, int> _circuitOpen = new(StringComparer.OrdinalIgnoreCase);
    private Func<int>? _configVersionProvider;

    public OrchestratorMetrics()
    {
        _meter = new Meter(MeterName);

        _requests = _meter.CreateCounter<long>(
            "orch_requests",
            unit: "{request}",
            description: "Chat turns by outcome");

        _requestLatencyMs = _meter.CreateHistogram<double>(
            "orch_request_latency_ms",
            unit: "ms",
            description: "End-to-end turn latency");

        _ttftMs = _meter.CreateHistogram<double>(
            "orch_time_to_first_token_ms",
            unit: "ms",
            description: "Time to first streamed token");

        _agentLatencyMs = _meter.CreateHistogram<double>(
            "orch_agent_latency_ms",
            unit: "ms",
            description: "Per-agent tool call latency");

        _toolCalls = _meter.CreateCounter<long>(
            "orch_tool_calls",
            unit: "{call}",
            description: "Tool calls by agent and status");

        _quotaRejections = _meter.CreateCounter<long>(
            "orch_quota_rejections",
            unit: "{rejection}",
            description: "Turns rejected for quota");

        _inFlightRejections = _meter.CreateCounter<long>(
            "orch_inflight_rejections",
            unit: "{rejection}",
            description: "Turns rejected because another request is in flight");

        _llmPromptTokens = _meter.CreateCounter<long>(
            "orch_llm_prompt_tokens",
            unit: "{token}",
            description: "Router LLM prompt tokens");

        _llmCompletionTokens = _meter.CreateCounter<long>(
            "orch_llm_completion_tokens",
            unit: "{token}",
            description: "Router LLM completion tokens");

        _meter.CreateObservableGauge(
            "orch_circuit_breaker_open",
            ObserveCircuitBreaker,
            unit: "{state}",
            description: "1 if circuit is open for the agent, else 0");

        _meter.CreateObservableGauge(
            "orch_config_version",
            () => _configVersionProvider?.Invoke() ?? 0,
            unit: "{version}",
            description: "Effective config version");
    }

    public void SetConfigVersionProvider(Func<int> provider) =>
        _configVersionProvider = provider;

    public void SetCircuitOpen(string agentName, bool open) =>
        _circuitOpen[agentName] = open ? 1 : 0;

    public void RecordTurn(RoutingResult result)
    {
        var outcome = NormalizeOutcome(result);
        _requests.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _requestLatencyMs.Record(result.LatencyMs, new KeyValuePair<string, object?>("outcome", outcome));

        if (result.TimeToFirstTokenMs is { } ttft)
            _ttftMs.Record(ttft);

        if (result.Outcome is TurnOutcomes.QuotaExceeded)
            _quotaRejections.Add(1);

        if (IsInFlightRejection(result))
            _inFlightRejections.Add(1);

        if (result.PromptTokens is { } prompt)
            _llmPromptTokens.Add(prompt);

        if (result.CompletionTokens is { } completion)
            _llmCompletionTokens.Add(completion);

        foreach (var call in result.ToolCalls)
        {
            _toolCalls.Add(
                1,
                new KeyValuePair<string, object?>("agent", call.AgentName),
                new KeyValuePair<string, object?>("status", call.Status));

            if (call.LatencyMs is { } agentMs)
            {
                _agentLatencyMs.Record(
                    agentMs,
                    new KeyValuePair<string, object?>("agent", call.AgentName),
                    new KeyValuePair<string, object?>("status", call.Status));
            }
        }
    }

    public void Dispose() => _meter.Dispose();

    private IEnumerable<Measurement<int>> ObserveCircuitBreaker()
    {
        foreach (var (agent, open) in _circuitOpen)
            yield return new Measurement<int>(open, new KeyValuePair<string, object?>("agent", agent));
    }

    private static string NormalizeOutcome(RoutingResult result)
    {
        if (IsInFlightRejection(result))
            return "in_flight";
        return string.IsNullOrWhiteSpace(result.Outcome) ? "unknown" : result.Outcome;
    }

    public static bool IsInFlightRejection(RoutingResult result) =>
        result.Outcome is TurnOutcomes.Error
        && string.Equals(
            result.Answer,
            "Please wait for your previous request to finish.",
            StringComparison.Ordinal);
}

/// <summary>Structured log property names (never log raw employee IDs).</summary>
public static class LogScopes
{
    public const string TurnId = "turn_id";
    public const string SessionId = "session_id";
    public const string EmployeeKey = "employee_key";

    public static Dictionary<string, object> ForTurn(Guid turnId, Guid sessionId, string employeeKey) =>
        new()
        {
            [TurnId] = turnId.ToString("D"),
            [SessionId] = sessionId.ToString("D"),
            [EmployeeKey] = employeeKey
        };
}
