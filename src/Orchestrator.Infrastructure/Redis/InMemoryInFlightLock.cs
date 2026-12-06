using System.Collections.Concurrent;
using Orchestrator.Core.Quotas;

namespace Orchestrator.Infrastructure.Redis;

public sealed class InMemoryInFlightLock : IInFlightLock
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _locks = new(StringComparer.Ordinal);

    public Task<bool> TryAcquireAsync(
        string employeeId,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = RedisKeys.InFlight(employeeId);
        var now = DateTimeOffset.UtcNow;

        while (true)
        {
            if (_locks.TryGetValue(key, out var expires) && expires > now)
                return Task.FromResult(false);

            if (expires != default)
                _locks.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, expires));

            if (_locks.TryAdd(key, now.Add(ttl)))
                return Task.FromResult(true);

            // lost race; retry
        }
    }

    public Task ReleaseAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _locks.TryRemove(RedisKeys.InFlight(employeeId), out _);
        return Task.CompletedTask;
    }
}
