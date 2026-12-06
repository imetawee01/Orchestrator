namespace Orchestrator.Core.Auth;

/// <summary>Console features that groups grant to their members. Admin roles implicitly hold every feature.</summary>
public static class OrchestratorFeatures
{
    public const string Chat = "chat";
    public const string Logs = "logs";
    public const string Model = "model";
    public const string Agents = "agents";
    public const string Quotas = "quotas";
    public const string Prompt = "prompt";
    public const string ApiKeys = "api";
    public const string Access = "access";

    public sealed record FeatureDefinition(string Id, string Title, string Description);

    public static IReadOnlyList<FeatureDefinition> Catalog { get; } =
    [
        new(Chat, "Chat", "Ask the assistant, start new sessions, send feedback, see remaining quota."),
        new(Logs, "Turn logs", "See routing logs for the user's own chat turns."),
        new(Model, "Model", "Router model settings, configuration reload, versions and rollback."),
        new(Agents, "Agents", "Add, edit, test and delete downstream agents."),
        new(Quotas, "Quotas", "Daily request limits per role."),
        new(Prompt, "Prompt", "Edit the system prompt."),
        new(ApiKeys, "API keys", "Issue and revoke third-party API keys, view the curl catalog."),
        new(Access, "Access management", "Manage users, groups and their features."),
    ];

    public static IReadOnlySet<string> All { get; } =
        new HashSet<string>(Catalog.Select(f => f.Id), StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Sanitize(IEnumerable<string>? ids)
    {
        var picked = new HashSet<string>(
            (ids ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.OrdinalIgnoreCase);
        return Catalog.Where(f => picked.Contains(f.Id)).Select(f => f.Id).ToList();
    }

    public static string Title(string id) =>
        Catalog.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase))?.Title ?? id;
}
