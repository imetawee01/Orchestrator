using System.Diagnostics.Metrics;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Observability;
using Orchestrator.Core.Routing;
using Orchestrator.Core.Tracing;

namespace Orchestrator.UnitTests.Observability;

public sealed class OrchestratorMetricsTests
{
    [Fact]
    public void RecordTurn_emits_request_and_token_instruments()
    {
        using var metrics = new OrchestratorMetrics();
        using var listener = new MeterListener();
        var measurements = new List<(string Name, double Value, string? Outcome)>();

        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == OrchestratorMetrics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };

        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            string? outcome = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "outcome")
                    outcome = tag.Value?.ToString();
            }

            measurements.Add((instrument.Name, measurement, outcome));
        });

        listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
        {
            string? outcome = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "outcome")
                    outcome = tag.Value?.ToString();
            }

            measurements.Add((instrument.Name, measurement, outcome));
        });

        listener.Start();

        var result = new RoutingResult(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "hello",
            TurnOutcomes.Answered,
            9,
            [],
            null,
            1,
            PromptTokens: 12,
            CompletionTokens: 4,
            IsConfirmation: false,
            MessageMasked: "hello",
            LatencyMs: 42,
            ToolCalls:
            [
                new ToolCallTrace(1, "knowledge", "q", null, AgentStatuses.Done, null, 15)
            ],
            TimeToFirstTokenMs: 7);

        metrics.RecordTurn(result);
        listener.RecordObservableInstruments();

        Assert.Contains(measurements, m => m.Name == "orch_requests" && m.Outcome == TurnOutcomes.Answered);
        Assert.Contains(measurements, m => m.Name == "orch_request_latency_ms" && m.Value == 42);
        Assert.Contains(measurements, m => m.Name == "orch_time_to_first_token_ms" && m.Value == 7);
        Assert.Contains(measurements, m => m.Name == "orch_llm_prompt_tokens" && m.Value == 12);
        Assert.Contains(measurements, m => m.Name == "orch_llm_completion_tokens" && m.Value == 4);
        Assert.Contains(measurements, m => m.Name == "orch_tool_calls" && m.Value == 1);
        Assert.Contains(measurements, m => m.Name == "orch_agent_latency_ms" && m.Value == 15);
    }

    [Fact]
    public void RecordTurn_quota_and_inflight_increment_rejection_counters()
    {
        using var metrics = new OrchestratorMetrics();
        using var listener = new MeterListener();
        var names = new List<string>();

        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == OrchestratorMetrics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, _, _, _) => names.Add(instrument.Name));
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) => names.Add(instrument.Name));
        listener.Start();

        metrics.RecordTurn(new RoutingResult(
            Guid.NewGuid(), Guid.NewGuid(), "limit", TurnOutcomes.QuotaExceeded, 0,
            [], null, 0, null, null, false, null, 1, []));

        metrics.RecordTurn(new RoutingResult(
            Guid.NewGuid(), Guid.NewGuid(),
            "Please wait for your previous request to finish.",
            TurnOutcomes.Error, 0, [], null, 0, null, null, false, null, 1, []));

        Assert.Contains("orch_quota_rejections", names);
        Assert.Contains("orch_inflight_rejections", names);
    }

    [Fact]
    public void LogScopes_never_includes_raw_employee_id_key()
    {
        var scope = LogScopes.ForTurn(Guid.NewGuid(), Guid.NewGuid(), "abc123");
        Assert.Equal("abc123", scope[LogScopes.EmployeeKey]);
        Assert.False(scope.ContainsKey("employee_id"));
        Assert.False(scope.ContainsKey("EmployeeId"));
    }
}
