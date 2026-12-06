using System.Collections.Concurrent;
using Orchestrator.Core.Sessions;

namespace Orchestrator.Infrastructure.Redis;

public sealed class InMemoryPendingActionStore : IPendingActionStore
{
    private readonly ConcurrentDictionary<Guid, (PendingAction Action, DateTimeOffset Expires)> _pending = new();

    public Task<PendingAction?> GetAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_pending.TryGetValue(sessionId, out var entry))
            return Task.FromResult<PendingAction?>(null);

        if (entry.Expires <= DateTimeOffset.UtcNow)
        {
            _pending.TryRemove(sessionId, out _);
            return Task.FromResult<PendingAction?>(null);
        }

        return Task.FromResult<PendingAction?>(entry.Action);
    }

    public Task SetAsync(
        Guid sessionId,
        PendingAction action,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _pending[sessionId] = (action, DateTimeOffset.UtcNow.Add(ttl));
        return Task.CompletedTask;
    }

    public Task ClearAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _pending.TryRemove(sessionId, out _);
        return Task.CompletedTask;
    }
}
