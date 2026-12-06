using Orchestrator.Core.Quotas;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Redis;

public sealed class RedisQuotaStore : IQuotaStore
{
    // KEYS[1]=quota key, ARGV[1]=limit, ARGV[2]=ttl seconds
    // Returns {used, allowed} where allowed is 1/0.
    private const string IncrementScript = """
        local used = redis.call('INCR', KEYS[1])
        if used == 1 then
          redis.call('EXPIRE', KEYS[1], tonumber(ARGV[2]))
        end
        if used > tonumber(ARGV[1]) then
          used = redis.call('DECR', KEYS[1])
          return {used, 0}
        end
        return {used, 1}
        """;

    private readonly IDatabase _db;
    private readonly TimeSpan _keyTtl;

    public RedisQuotaStore(IConnectionMultiplexer mux, TimeSpan? keyTtl = null)
    {
        _db = mux.GetDatabase();
        // Keep keys a bit longer than one day so midnight rollover is clean.
        _keyTtl = keyTtl ?? TimeSpan.FromHours(36);
    }

    public async Task<QuotaIncrementResult> TryIncrementAsync(
        string employeeId,
        string dateKey,
        int limit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = RedisKeys.Quota(employeeId, dateKey);
        var result = (RedisResult[]?)await _db.ScriptEvaluateAsync(
            IncrementScript,
            [key],
            [limit, (int)_keyTtl.TotalSeconds]).ConfigureAwait(false);

        if (result is null || result.Length < 2)
            throw new InvalidOperationException("Quota Lua script returned an unexpected result.");

        var used = (long)result[0];
        var allowed = (int)result[1] == 1;
        var remaining = Math.Max(0, limit - (int)used);
        return new QuotaIncrementResult(used, allowed, remaining);
    }

    public async Task<int> GetUsedAsync(
        string employeeId,
        string dateKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _db.StringGetAsync(RedisKeys.Quota(employeeId, dateKey)).ConfigureAwait(false);
        return value.HasValue ? (int)value : 0;
    }

    public async Task DecrementAsync(
        string employeeId,
        string dateKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = RedisKeys.Quota(employeeId, dateKey);
        var used = await _db.StringDecrementAsync(key).ConfigureAwait(false);
        if (used < 0)
            await _db.StringSetAsync(key, 0).ConfigureAwait(false);
    }
}
