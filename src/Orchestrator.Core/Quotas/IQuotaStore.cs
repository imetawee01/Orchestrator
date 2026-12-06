namespace Orchestrator.Core.Quotas;

public sealed record QuotaIncrementResult(long Used, bool Allowed, int Remaining);

public interface IQuotaStore
{
    /// <summary>
    /// Atomically increments the daily counter. If the new value exceeds <paramref name="limit"/>,
    /// decrements back and returns <see cref="QuotaIncrementResult.Allowed"/> = false.
    /// Exempt callers should skip this and treat remaining as unlimited.
    /// </summary>
    Task<QuotaIncrementResult> TryIncrementAsync(
        string employeeId,
        string dateKey,
        int limit,
        CancellationToken cancellationToken = default);

    Task<int> GetUsedAsync(
        string employeeId,
        string dateKey,
        CancellationToken cancellationToken = default);

    Task DecrementAsync(
        string employeeId,
        string dateKey,
        CancellationToken cancellationToken = default);
}
