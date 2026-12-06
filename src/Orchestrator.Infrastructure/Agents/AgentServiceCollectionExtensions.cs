using Microsoft.Extensions.DependencyInjection;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Llm;

namespace Orchestrator.Infrastructure.Agents;

public static class AgentServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestratorRouting(this IServiceCollection services)
    {
        // Per-call CancelAfter(agent.TimeoutS) owns the deadline. HttpClient's default
        // 100s timeout was cutting off slow ticket creates before agent.TimeoutS applied.
        services.AddHttpClient(OpenAiCompatibleRouterLlm.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddHttpClient(AgentClient.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        services.AddSingleton<IAgentCircuitBreaker>(sp =>
        {
            var config = sp.GetRequiredService<IConfigSnapshotProvider>();
            return new AgentCircuitBreaker(() =>
            {
                var resilience = config.Current.Orchestrator.Resilience;
                return (
                    resilience.CircuitBreakerFailures,
                    TimeSpan.FromSeconds(resilience.CircuitBreakerBreakSeconds));
            });
        });

        services.AddSingleton<IRouterLlm, OpenAiCompatibleRouterLlm>();
        services.AddSingleton<IRouterModelCatalog, RouterModelCatalog>();
        services.AddSingleton<IAgentInvoker, AgentClient>();
        services.AddSingleton<RoutingLoop>();
        return services;
    }
}
