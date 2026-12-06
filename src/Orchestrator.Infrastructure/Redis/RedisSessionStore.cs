using System.Text.Json;
using Orchestrator.Core.Sessions;
using StackExchange.Redis;

namespace Orchestrator.Infrastructure.Redis;

public sealed class RedisSessionStore : ISessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly IDatabase _db;

    public RedisSessionStore(IConnectionMultiplexer mux)
    {
        _db = mux.GetDatabase();
    }

    public async Task<ConversationSession?> GetAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _db.StringGetAsync(RedisKeys.Session(employeeId)).ConfigureAwait(false);
        if (!value.HasValue)
            return null;

        return JsonSerializer.Deserialize<ConversationSession>((string)value!, JsonOptions);
    }

    public async Task SaveAsync(
        ConversationSession session,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = JsonSerializer.Serialize(session, JsonOptions);
        await _db.StringSetAsync(RedisKeys.Session(session.EmployeeId), json, ttl).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _db.KeyDeleteAsync(RedisKeys.Session(employeeId)).ConfigureAwait(false);
    }
}
