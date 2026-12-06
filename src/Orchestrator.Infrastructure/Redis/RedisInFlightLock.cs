using Orchestrator.Core.Quotas;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Redis;

public sealed class RedisInFlightLock : IInFlightLock
{
    private readonly IDatabase _db;

    public RedisInFlightLock(IConnectionMultiplexer mux)
    {
        _db = mux.GetDatabase();
    }

    public async Task<bool> TryAcquireAsync(
        string employeeId,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _db.StringSetAsync(
            RedisKeys.InFlight(employeeId),
            "1",
            ttl,
            When.NotExists).ConfigureAwait(false);
    }

    public async Task ReleaseAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _db.KeyDeleteAsync(RedisKeys.InFlight(employeeId)).ConfigureAwait(false);
    }
}
