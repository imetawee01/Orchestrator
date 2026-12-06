using Orchestrator.Core.Quotas;

namespace Orchestrator.Infrastructure.Redis;

/// <summary>In-process quota store for unit tests and local runs without Redis.</summary>
public sealed class InMemoryQuotaStore : IQuotaStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal);

    public Task<QuotaIncrementResult> TryIncrementAsync(
        string employeeId,
        string dateKey,
        int limit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = RedisKeys.Quota(employeeId, dateKey);
        lock (_gate)
        {
            _counts.TryGetValue(key, out var current);
            var next = current + 1;
            if (next > limit)
            {
                var remaining = Math.Max(0, limit - (int)current);
                return Task.FromResult(new QuotaIncrementResult(current, false, remaining));
            }

            _counts[key] = next;
            return Task.FromResult(new QuotaIncrementResult(next, true, Math.Max(0, limit - (int)next)));
        }
    }

    public Task<int> GetUsedAsync(
        string employeeId,
        string dateKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_counts.TryGetValue(RedisKeys.Quota(employeeId, dateKey), out var used)
                ? (int)used
                : 0);
        }
    }

    public Task DecrementAsync(
        string employeeId,
        string dateKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = RedisKeys.Quota(employeeId, dateKey);
        lock (_gate)
        {
            if (_counts.TryGetValue(key, out var used))
                _counts[key] = Math.Max(0, used - 1);
        }

        return Task.CompletedTask;
    }
}
