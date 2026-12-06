using System.Collections.Concurrent;
using Orchestrator.Core.Observability;

namespace Orchestrator.Infrastructure.Agents;

public interface IAgentCircuitBreaker
{
    bool IsOpen(string agentName);
    void RecordSuccess(string agentName);
    void RecordFailure(string agentName);
    IReadOnlyDictionary<string, bool> SnapshotOpenStates();
}

public sealed class AgentCircuitBreaker : IAgentCircuitBreaker
{
    private readonly ConcurrentDictionary<string, State> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<(int Failures, TimeSpan BreakDuration)> _settings;
    private OrchestratorMetrics? _metrics;

    public AgentCircuitBreaker(Func<(int Failures, TimeSpan BreakDuration)> settings)
    {
        _settings = settings;
    }

    public void AttachMetrics(OrchestratorMetrics metrics) => _metrics = metrics;

    public bool IsOpen(string agentName)
    {
        var state = _states.GetOrAdd(agentName, _ => new State());
        lock (state)
        {
            if (state.OpenedUntil is null)
            {
                Publish(agentName, open: false);
                return false;
            }

            if (DateTimeOffset.UtcNow >= state.OpenedUntil)
            {
                state.OpenedUntil = null;
                state.Failures = 0;
                Publish(agentName, open: false);
                return false;
            }

            Publish(agentName, open: true);
            return true;
        }
    }

    public void RecordSuccess(string agentName)
    {
        var state = _states.GetOrAdd(agentName, _ => new State());
        lock (state)
        {
            state.Failures = 0;
            state.OpenedUntil = null;
            Publish(agentName, open: false);
        }
    }

    public void RecordFailure(string agentName)
    {
        var (threshold, breakDuration) = _settings();
        var state = _states.GetOrAdd(agentName, _ => new State());
        lock (state)
        {
            state.Failures++;
            if (state.Failures >= threshold)
            {
                state.OpenedUntil = DateTimeOffset.UtcNow.Add(breakDuration);
                Publish(agentName, open: true);
            }
            else
            {
                Publish(agentName, open: false);
            }
        }
    }

    public IReadOnlyDictionary<string, bool> SnapshotOpenStates()
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, state) in _states)
        {
            lock (state)
            {
                result[name] = state.OpenedUntil is not null && DateTimeOffset.UtcNow < state.OpenedUntil;
            }
        }

        return result;
    }

    private void Publish(string agentName, bool open) =>
        _metrics?.SetCircuitOpen(agentName, open);

    private sealed class State
    {
        public int Failures;
        public DateTimeOffset? OpenedUntil;
    }
}
