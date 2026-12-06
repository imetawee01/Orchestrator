using System.Text.Json;
using Orchestrator.Core.Sessions;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Redis;

public sealed class RedisPendingActionStore : IPendingActionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly IDatabase _db;

    public RedisPendingActionStore(IConnectionMultiplexer mux)
    {
        _db = mux.GetDatabase();
    }

    public async Task<PendingAction?> GetAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _db.StringGetAsync(RedisKeys.Pending(sessionId)).ConfigureAwait(false);
        if (!value.HasValue)
            return null;

        return JsonSerializer.Deserialize<PendingAction>((string)value!, JsonOptions);
    }

    public async Task SetAsync(
        Guid sessionId,
        PendingAction action,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = JsonSerializer.Serialize(action, JsonOptions);
        await _db.StringSetAsync(RedisKeys.Pending(sessionId), json, ttl).ConfigureAwait(false);
    }

    public async Task ClearAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _db.KeyDeleteAsync(RedisKeys.Pending(sessionId)).ConfigureAwait(false);
    }
}
