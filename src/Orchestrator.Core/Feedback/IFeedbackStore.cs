using Orchestrator.Core.Contracts;

namespace Orchestrator.Core.Feedback;

public interface IFeedbackStore
{
    Task SaveAsync(FeedbackEntry entry, CancellationToken cancellationToken = default);

    Task<FeedbackEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FeedbackEntry>> ListForTurnAsync(Guid turnId, CancellationToken cancellationToken = default);
}

public interface ITurnOwnershipStore
{
    void Remember(Guid turnId, string employeeId);

    bool BelongsTo(Guid turnId, string employeeId);
}
