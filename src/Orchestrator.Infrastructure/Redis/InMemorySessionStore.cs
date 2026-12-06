using System.Collections.Concurrent;
using Orchestrator.Core.Sessions;

namespace Orchestrator.Infrastructure.Redis;

public sealed class InMemorySessionStore : ISessionStore
{
    private readonly ConcurrentDictionary<string, ConversationSession> _sessions = new(StringComparer.Ordinal);

    public Task<ConversationSession?> GetAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sessions.TryGetValue(employeeId, out var session);
        return Task.FromResult(session);
    }

    public Task SaveAsync(ConversationSession session, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sessions[session.EmployeeId] = session;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sessions.TryRemove(employeeId, out _);
        return Task.CompletedTask;
    }
}
