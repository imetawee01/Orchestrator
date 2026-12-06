using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Infrastructure.ConfigStore;

/// <summary>
/// Persists config versions to <c>orch.ConfigVersions</c>, keeping the last 20 per file.
/// Keeps an in-memory mirror for fast CurrentVersion reads at request time.
/// </summary>
public sealed class EfConfigVersionStore : IConfigVersionStore
{
    public const int MaxVersionsPerFile = 20;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly InMemoryConfigVersionStore _memory = new();
    private readonly object _gate = new();

    public EfConfigVersionStore(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public int CurrentVersion => _memory.CurrentVersion;

    public int CurrentPromptVersion => _memory.CurrentPromptVersion;

    public ConfigVersionEntry Record(string fileName, string content, string changedBy, string? diffSummary = null)
    {
        var entry = _memory.Record(fileName, content, changedBy, diffSummary);

        // Fire-and-forget persist; failures should not break config reload.
        _ = PersistAsync(entry);
        _ = TrimAsync(fileName);

        return entry;
    }

    public IReadOnlyList<ConfigVersionEntry> GetVersions(string? fileName = null) =>
        _memory.GetVersions(fileName);

    public ConfigVersionEntry? GetVersion(int version) =>
        _memory.GetVersion(version);

    public async Task LoadFromDatabaseAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
        var rows = await db.ConfigVersions
            .AsNoTracking()
            .OrderBy(v => v.Version)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        lock (_gate)
        {
            foreach (var row in rows)
            {
                // Seed memory without re-persisting
                _memory.Record(row.FileName, row.Content, row.ChangedBy, row.DiffSummary);
            }
        }
    }

    private async Task PersistAsync(ConfigVersionEntry entry)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
            db.ConfigVersions.Add(new ConfigVersionEntity
            {
                FileName = entry.FileName,
                Content = entry.Content,
                ChangedBy = entry.ChangedBy,
                ChangedAt = entry.ChangedAt,
                DiffSummary = entry.DiffSummary
            });
            await db.SaveChangesAsync().ConfigureAwait(false);
        }
        catch
        {
            // swallowed: in-memory remains source of truth for the process
        }
    }

    private async Task TrimAsync(string fileName)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
            var old = await db.ConfigVersions
                .Where(v => v.FileName == fileName)
                .OrderByDescending(v => v.Version)
                .Skip(MaxVersionsPerFile)
                .ToListAsync()
                .ConfigureAwait(false);

            if (old.Count == 0)
                return;

            db.ConfigVersions.RemoveRange(old);
            await db.SaveChangesAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore trim failures
        }
    }
}
