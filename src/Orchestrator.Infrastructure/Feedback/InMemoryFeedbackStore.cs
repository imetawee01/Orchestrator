using System.Collections.Concurrent;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Feedback;

namespace Orchestrator.Infrastructure.Feedback;

public sealed class InMemoryFeedbackStore : IFeedbackStore
{
    private readonly ConcurrentDictionary<Guid, FeedbackEntry> _byId = new();

    public Task SaveAsync(FeedbackEntry entry, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _byId[entry.Id] = entry;
        return Task.CompletedTask;
    }

    public Task<FeedbackEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _byId.TryGetValue(id, out var entry);
        return Task.FromResult(entry);
    }

    public Task<IReadOnlyList<FeedbackEntry>> ListForTurnAsync(
        Guid turnId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<FeedbackEntry> list = _byId.Values
            .Where(e => e.TurnId == turnId)
            .OrderByDescending(e => e.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }
}

public sealed class InMemoryTurnOwnershipStore : ITurnOwnershipStore
{
    private readonly ConcurrentDictionary<Guid, string> _turns = new();

    public void Remember(Guid turnId, string employeeId) =>
        _turns[turnId] = employeeId;

    public bool BelongsTo(Guid turnId, string employeeId) =>
        _turns.TryGetValue(turnId, out var owner) &&
        string.Equals(owner, employeeId, StringComparison.Ordinal);
}
