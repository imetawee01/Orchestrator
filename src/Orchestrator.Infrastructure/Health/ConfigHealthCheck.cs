using Microsoft.Extensions.Diagnostics.HealthChecks;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Infrastructure.Health;

public sealed class ConfigHealthCheck : IHealthCheck
{
    private readonly IConfigSnapshotProvider _config;

    public ConfigHealthCheck(IConfigSnapshotProvider config) => _config = config;

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var snap = _config.Current;
            if (snap.Agents.Agents.Count == 0)
                return Task.FromResult(HealthCheckResult.Unhealthy("No agents configured."));

            return Task.FromResult(HealthCheckResult.Healthy(
                $"config v{snap.ConfigVersion}, prompt v{snap.PromptVersion}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("Config invalid.", ex));
        }
    }
}
