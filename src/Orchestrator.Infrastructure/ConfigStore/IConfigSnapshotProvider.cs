namespace Orchestrator.Infrastructure.ConfigStore;

public interface IConfigSnapshotProvider
{
    ValidatedConfigSnapshot Current { get; }

    /// <summary>
    /// Attempts to reload from disk. On validation failure, keeps the previous snapshot
    /// and returns a failed result without throwing.
    /// </summary>
    ConfigReloadResult Reload();
}

public sealed record ConfigReloadResult(
    bool Succeeded,
    ValidatedConfigSnapshot Snapshot,
    IReadOnlyList<string> Errors)
{
    public static ConfigReloadResult Ok(ValidatedConfigSnapshot snapshot) =>
        new(true, snapshot, []);

    public static ConfigReloadResult Fail(ValidatedConfigSnapshot previous, IEnumerable<string> errors) =>
        new(false, previous, errors.ToList());
}
