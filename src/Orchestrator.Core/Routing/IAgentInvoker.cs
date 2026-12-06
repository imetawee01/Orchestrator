using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;

namespace Orchestrator.Core.Routing;

public interface IAgentInvoker
{
    Task<AgentResponse> InvokeAsync(
        AgentOptions agent,
        AgentRequest request,
        string? userAccessToken,
        CancellationToken cancellationToken = default);
}
