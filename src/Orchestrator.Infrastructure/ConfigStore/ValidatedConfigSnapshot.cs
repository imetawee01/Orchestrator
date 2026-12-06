using Orchestrator.Core.Configuration;

namespace Orchestrator.Infrastructure.ConfigStore;

/// <summary>
/// Immutable snapshot of the last successfully validated configuration.
/// In-flight requests should capture this at start so they finish with a stable view.
/// </summary>
public sealed class ValidatedConfigSnapshot
{
    public required OrchestratorOptions Orchestrator { get; init; }
    public required AgentsOptions Agents { get; init; }
    public required QuotasOptions Quotas { get; init; }
    public required string SystemPromptTemplate { get; init; }
    public required int ConfigVersion { get; init; }
    public required int PromptVersion { get; init; }
    public required DateTimeOffset LoadedAt { get; init; }
}
