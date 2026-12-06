using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Feedback;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Infrastructure.Persistence;

public sealed class EfFeedbackStore : IFeedbackStore
{
    private readonly IServiceScopeFactory _scopeFactory;

    public EfFeedbackStore(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task SaveAsync(FeedbackEntry entry, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
        db.Feedback.Add(new FeedbackEntity
        {
            TurnId = entry.TurnId,
            Rating = entry.Rating,
            Comment = entry.Comment,
            CorrectedAnswer = entry.CorrectedAnswer,
            CreatedAt = entry.CreatedAt
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<FeedbackEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult<FeedbackEntry?>(null);

    public async Task<IReadOnlyList<FeedbackEntry>> ListForTurnAsync(
        Guid turnId,
        CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
        var rows = await db.Feedback
            .AsNoTracking()
            .Where(f => f.TurnId == turnId)
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(r => new FeedbackEntry(
            Guid.Empty,
            r.TurnId,
            string.Empty,
            r.Rating,
            r.Comment,
            r.CorrectedAnswer,
            r.CreatedAt)).ToList();
    }
}
