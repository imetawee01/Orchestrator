namespace Orchestrator.Core.Sessions;

public interface ISessionStore
{
    Task<ConversationSession?> GetAsync(string employeeId, CancellationToken cancellationToken = default);

    Task SaveAsync(ConversationSession session, TimeSpan ttl, CancellationToken cancellationToken = default);

    Task DeleteAsync(string employeeId, CancellationToken cancellationToken = default);
}
