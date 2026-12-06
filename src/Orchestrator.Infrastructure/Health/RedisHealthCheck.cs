using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Health;

public sealed class RedisHealthCheck : IHealthCheck
{
    private readonly IConnectionMultiplexer? _mux;
    private readonly bool _useInMemory;

    public RedisHealthCheck(IConnectionMultiplexer? mux, bool useInMemory)
    {
        _mux = mux;
        _useInMemory = useInMemory;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (_useInMemory || _mux is null)
            return HealthCheckResult.Healthy("In-memory stores (Redis not required).");

        try
        {
            var pong = await _mux.GetDatabase().PingAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            return HealthCheckResult.Healthy($"Redis ping {pong.TotalMilliseconds:F0}ms");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Redis unreachable.", ex);
        }
    }
}
