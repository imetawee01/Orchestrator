using System.Collections.Concurrent;

namespace Orchestrator.Infrastructure.ConfigStore;

/// <summary>
/// Keeps the last <see cref="MaxVersionsPerFile"/> versions per config file in memory.
/// Milestone 6 will persist these to <c>orch.ConfigVersions</c>.
/// </summary>
public interface IConfigVersionStore
{
    int CurrentVersion { get; }
    int CurrentPromptVersion { get; }

    ConfigVersionEntry Record(string fileName, string content, string changedBy, string? diffSummary = null);

    IReadOnlyList<ConfigVersionEntry> GetVersions(string? fileName = null);

    ConfigVersionEntry? GetVersion(int version);
}

public sealed record ConfigVersionEntry(
    int Version,
    string FileName,
    string Content,
    string ChangedBy,
    DateTimeOffset ChangedAt,
    string? DiffSummary);

public sealed class InMemoryConfigVersionStore : IConfigVersionStore
{
    public const int MaxVersionsPerFile = 20;

    private readonly object _gate = new();
    private int _nextVersion = 1;
    private int _promptVersion;
    private readonly ConcurrentDictionary<string, LinkedList<ConfigVersionEntry>> _byFile =
        new(StringComparer.OrdinalIgnoreCase);

    public int CurrentVersion { get; private set; }

    public int CurrentPromptVersion => _promptVersion;

    public ConfigVersionEntry Record(string fileName, string content, string changedBy, string? diffSummary = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(changedBy);

        lock (_gate)
        {
            var entry = new ConfigVersionEntry(
                _nextVersion++,
                fileName,
                content,
                changedBy,
                DateTimeOffset.UtcNow,
                diffSummary);

            var list = _byFile.GetOrAdd(fileName, _ => new LinkedList<ConfigVersionEntry>());
            list.AddLast(entry);
            while (list.Count > MaxVersionsPerFile)
                list.RemoveFirst();

            CurrentVersion = entry.Version;
            if (string.Equals(fileName, ConfigFileNames.SystemPrompt, StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith("orchestrator_system.md", StringComparison.OrdinalIgnoreCase))
            {
                _promptVersion = entry.Version;
            }

            return entry;
        }
    }

    public IReadOnlyList<ConfigVersionEntry> GetVersions(string? fileName = null)
    {
        lock (_gate)
        {
            IEnumerable<ConfigVersionEntry> query = _byFile.Values.SelectMany(l => l);
            if (!string.IsNullOrWhiteSpace(fileName))
                query = query.Where(e => string.Equals(e.FileName, fileName, StringComparison.OrdinalIgnoreCase));

            return query.OrderByDescending(e => e.Version).ToList();
        }
    }

    public ConfigVersionEntry? GetVersion(int version)
    {
        lock (_gate)
        {
            return _byFile.Values.SelectMany(l => l).FirstOrDefault(e => e.Version == version);
        }
    }
}
