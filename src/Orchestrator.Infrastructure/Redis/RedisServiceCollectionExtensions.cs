using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orchestrator.Core.Quotas;
using Orchestrator.Core.Sessions;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Redis;

public static class RedisServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestratorRedis(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Redis");
        var useInMemory = configuration.GetValue("Redis:UseInMemory", string.IsNullOrWhiteSpace(connectionString));

        if (useInMemory)
        {
            services.AddSingleton<IQuotaStore, InMemoryQuotaStore>();
            services.AddSingleton<IInFlightLock, InMemoryInFlightLock>();
            services.AddSingleton<ISessionStore, InMemorySessionStore>();
            services.AddSingleton<IPendingActionStore, InMemoryPendingActionStore>();
            return services;
        }

        services.AddSingleton<IConnectionMultiplexer>(_ =>
            ConnectionMultiplexer.Connect(connectionString!));

        services.AddSingleton<IQuotaStore, RedisQuotaStore>();
        services.AddSingleton<IInFlightLock, RedisInFlightLock>();
        services.AddSingleton<ISessionStore, RedisSessionStore>();
        services.AddSingleton<IPendingActionStore, RedisPendingActionStore>();
        return services;
    }
}
