namespace Orchestrator.Core.Quotas;

public interface IInFlightLock
{
    /// <summary>
    /// Attempts to acquire <c>inflight:{employeeId}</c> with the given TTL.
    /// Returns false if already held.
    /// </summary>
    Task<bool> TryAcquireAsync(string employeeId, TimeSpan ttl, CancellationToken cancellationToken = default);

    Task ReleaseAsync(string employeeId, CancellationToken cancellationToken = default);
}
