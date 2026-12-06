namespace Orchestrator.Infrastructure.ConfigStore;

public static class ConfigFileNames
{
    public const string Orchestrator = "orchestrator.yaml";
    public const string Agents = "agents.yaml";
    public const string Quotas = "quotas.yaml";
    public const string SystemPrompt = "orchestrator_system.md";

    public static readonly IReadOnlyList<string> YamlFiles =
    [
        Orchestrator,
        Agents,
        Quotas
    ];
}
