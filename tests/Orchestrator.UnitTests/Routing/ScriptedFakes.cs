using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;

namespace Orchestrator.UnitTests.Routing;

internal sealed class ScriptedRouterLlm : IRouterLlm
{
    private readonly Queue<RouterLlmResult> _results;

    public ScriptedRouterLlm(params RouterLlmResult[] results) =>
        _results = new Queue<RouterLlmResult>(results);

    public List<IReadOnlyList<(string Role, string Content)>> SeenMessages { get; } = [];

    public int CallCount { get; private set; }

    public Task<RouterLlmResult> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<AgentToolSchema> tools,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        SeenMessages.Add(messages.ToList());
        if (_results.Count == 0)
            return Task.FromResult(new RouterLlmResult("fallback", [], 1, 1));

        return Task.FromResult(_results.Dequeue());
    }
}

internal sealed class ScriptedAgentInvoker : IAgentInvoker
{
    private readonly Dictionary<string, Queue<AgentResponse>> _byAgent;

    public ScriptedAgentInvoker(Dictionary<string, Queue<AgentResponse>> byAgent) =>
        _byAgent = byAgent;

    public List<(string Agent, AgentRequest Request)> Calls { get; } = [];

    public Task<AgentResponse> InvokeAsync(
        AgentOptions agent,
        AgentRequest request,
        string? userAccessToken,
        CancellationToken cancellationToken = default)
    {
        Calls.Add((agent.Name, request));
        if (_byAgent.TryGetValue(agent.Name, out var q) && q.Count > 0)
            return Task.FromResult(q.Dequeue());

        return Task.FromResult(AgentResponse.Error($"No script for {agent.Name}"));
    }
}
