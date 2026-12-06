namespace Orchestrator.Core.Sessions;

public interface IPendingActionStore
{
    Task<PendingAction?> GetAsync(Guid sessionId, CancellationToken cancellationToken = default);

    Task SetAsync(Guid sessionId, PendingAction action, TimeSpan ttl, CancellationToken cancellationToken = default);

    Task ClearAsync(Guid sessionId, CancellationToken cancellationToken = default);
}
