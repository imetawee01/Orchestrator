using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Orchestrator.Core.Observability;
using Orchestrator.Infrastructure.Agents;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Health;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Observability;

public static class ObservabilityServiceCollectionExtensions
{
    public const string ReadyTag = "ready";

    public static IServiceCollection AddOrchestratorObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton<OrchestratorMetrics>();

        var redisInMemory = configuration.GetValue(
            "Redis:UseInMemory",
            string.IsNullOrWhiteSpace(configuration.GetConnectionString("Redis")));
        var persistenceInMemory = configuration.GetValue("Persistence:UseInMemory", true);
        var skipRouterModel = configuration.GetValue("HealthChecks:SkipRouterModel", false);

        services.AddSingleton(sp =>
            new RedisHealthCheck(
                sp.GetService<IConnectionMultiplexer>(),
                redisInMemory));

        services.AddSingleton(sp =>
            new SqlServerHealthCheck(sp.GetRequiredService<IServiceScopeFactory>(), persistenceInMemory));

        services.AddSingleton(sp =>
            new RouterModelHealthCheck(
                sp.GetRequiredService<IConfigSnapshotProvider>(),
                sp.GetRequiredService<IHttpClientFactory>(),
                skipRouterModel));

        services.AddSingleton<ConfigHealthCheck>();

        services.AddHealthChecks()
            .Add(new HealthCheckRegistration(
                "config",
                sp => sp.GetRequiredService<ConfigHealthCheck>(),
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag]))
            .Add(new HealthCheckRegistration(
                "redis",
                sp => sp.GetRequiredService<RedisHealthCheck>(),
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag]))
            .Add(new HealthCheckRegistration(
                "sqlserver",
                sp => sp.GetRequiredService<SqlServerHealthCheck>(),
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag]))
            .Add(new HealthCheckRegistration(
                "router_model",
                sp => sp.GetRequiredService<RouterModelHealthCheck>(),
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag]));

        return services;
    }

    public static void BindOrchestratorMetricsProviders(this IServiceProvider services)
    {
        var metrics = services.GetRequiredService<OrchestratorMetrics>();
        var config = services.GetRequiredService<IConfigSnapshotProvider>();
        metrics.SetConfigVersionProvider(() => config.Current.ConfigVersion);

        if (services.GetService<IAgentCircuitBreaker>() is AgentCircuitBreaker breaker)
            breaker.AttachMetrics(metrics);
    }
}
