using Orchestrator.Core.Configuration;

namespace Orchestrator.Infrastructure.ConfigStore;

public sealed record ConfigWriteResult(bool Succeeded, ValidatedConfigSnapshot Snapshot, IReadOnlyList<string> Errors)
{
    public static ConfigWriteResult Ok(ValidatedConfigSnapshot snapshot) => new(true, snapshot, []);
    public static ConfigWriteResult Fail(ValidatedConfigSnapshot previous, IEnumerable<string> errors) =>
        new(false, previous, errors.ToList());
}

public interface IConfigAdminService
{
    string ConfigDirectory { get; }
    string ContentRoot { get; }

    object GetEffectiveConfigRedacted();
    OrchestratorOptions GetOrchestratorRedacted();

    ConfigWriteResult PutOrchestrator(OrchestratorOptions options, string changedBy);
    ConfigWriteResult PutQuotas(QuotasOptions options, string changedBy);
    ConfigWriteResult PutAgents(AgentsOptions options, string changedBy);
    ConfigWriteResult PutAgent(AgentOptions agent, string changedBy);
    ConfigWriteResult DeleteAgent(string name, string changedBy);
    ConfigWriteResult PutPrompt(string markdown, string changedBy);

    IReadOnlyList<ConfigVersionEntry> GetVersions(string? fileName = null);
    ConfigWriteResult Rollback(int version, string changedBy);
}
