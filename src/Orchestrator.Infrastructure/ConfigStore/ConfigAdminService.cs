using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Infrastructure.ConfigStore;

public sealed class ConfigAdminService : IConfigAdminService
{
    private static readonly Regex EnvPlaceholderPattern = new(
        @"\$\{ENV:[A-Za-z_][A-Za-z0-9_]*\}",
        RegexOptions.Compiled);

    private readonly YamlConfigSnapshotProvider _provider;
    private readonly YamlConfigLoader _loader;
    private readonly IConfigVersionStore _versions;
    private readonly ILogger<ConfigAdminService> _logger;

    public ConfigAdminService(
        IConfigSnapshotProvider provider,
        YamlConfigLoader loader,
        IConfigVersionStore versions,
        ILogger<ConfigAdminService> logger)
    {
        _provider = provider as YamlConfigSnapshotProvider
                    ?? throw new InvalidOperationException("Config admin requires YamlConfigSnapshotProvider.");
        _loader = loader;
        _versions = versions;
        _logger = logger;
    }

    public string ConfigDirectory => _provider.ConfigDirectory;
    public string ContentRoot => _provider.ContentRoot;

    public object GetEffectiveConfigRedacted()
    {
        var snap = _provider.Current;
        var orch = GetOrchestratorRedacted();

        return new
        {
            orchestrator = orch,
            agents = snap.Agents.Agents.Select(a =>
            {
                var copy = CloneViaJson(a);
                if (!string.IsNullOrEmpty(copy.ApiKey))
                    copy.ApiKey = "[REDACTED]";
                return copy;
            }),
            quotas = snap.Quotas,
            prompt = snap.SystemPromptTemplate,
            config_version = snap.ConfigVersion,
            prompt_version = snap.PromptVersion
        };
    }

    public OrchestratorOptions GetOrchestratorRedacted()
    {
        var orch = CloneViaJson(_provider.Current.Orchestrator);
        RedactSecrets(orch);
        return orch;
    }

    public ConfigWriteResult PutOrchestrator(OrchestratorOptions options, string changedBy)
    {
        // Keep existing model secrets when the UI sends blank / [REDACTED].
        var current = _provider.Current.Orchestrator;
        foreach (var (name, model) in options.Models)
        {
            if (IsOmittedSecret(model.ApiKey) &&
                current.Models.TryGetValue(name, out var existing))
            {
                model.ApiKey = existing.ApiKey;
            }
        }

        var yaml = _loader.Serialize(options);
        return WriteAndReload(ConfigFileNames.Orchestrator, yaml, changedBy, isPrompt: false);
    }

    public ConfigWriteResult PutQuotas(QuotasOptions options, string changedBy)
    {
        var yaml = _loader.Serialize(options);
        return WriteAndReload(ConfigFileNames.Quotas, yaml, changedBy, isPrompt: false);
    }

    public ConfigWriteResult PutAgents(AgentsOptions options, string changedBy)
    {
        var yaml = _loader.Serialize(options);
        return WriteAndReload(ConfigFileNames.Agents, yaml, changedBy, isPrompt: false);
    }

    public ConfigWriteResult PutAgent(AgentOptions agent, string changedBy)
    {
        var snap = _provider.Current;
        var list = snap.Agents.Agents.ToList();
        var idx = list.FindIndex(a => string.Equals(a.Name, agent.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            if (IsOmittedSecret(agent.ApiKey))
                agent.ApiKey = list[idx].ApiKey;
            list[idx] = agent;
        }
        else
        {
            list.Add(agent);
        }

        return PutAgents(new AgentsOptions { Agents = list }, changedBy);
    }

    public ConfigWriteResult DeleteAgent(string name, string changedBy)
    {
        var snap = _provider.Current;
        var list = snap.Agents.Agents
            .Where(a => !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (list.Count == snap.Agents.Agents.Count)
            return ConfigWriteResult.Fail(snap, [$"Agent '{name}' was not found."]);

        return PutAgents(new AgentsOptions { Agents = list }, changedBy);
    }

    public ConfigWriteResult PutPrompt(string markdown, string changedBy)
    {
        var promptPath = ResolvePromptPath(_provider.Current.Orchestrator.Assistant.SystemPromptFile);
        return WriteFileAndReload(
            ConfigFileNames.SystemPrompt,
            promptPath,
            markdown,
            changedBy,
            isPrompt: true);
    }

    public IReadOnlyList<ConfigVersionEntry> GetVersions(string? fileName = null) =>
        _versions.GetVersions(fileName);

    public ConfigWriteResult Rollback(int version, string changedBy)
    {
        var entry = _versions.GetVersion(version);
        if (entry is null)
            return ConfigWriteResult.Fail(_provider.Current, [$"Version {version} was not found."]);

        var path = ResolveFilePath(entry.FileName);
        return WriteFileAndReload(entry.FileName, path, entry.Content, changedBy, isPrompt: IsPromptFile(entry.FileName));
    }

    private ConfigWriteResult WriteAndReload(string fileName, string content, string changedBy, bool isPrompt)
    {
        var path = Path.Combine(ConfigDirectory, fileName);
        return WriteFileAndReload(fileName, path, content, changedBy, isPrompt);
    }

    private ConfigWriteResult WriteFileAndReload(
        string fileName,
        string path,
        string content,
        string changedBy,
        bool isPrompt)
    {
        // Validate by writing to a temp sibling then loading through validators.
        var previous = File.Exists(path) ? File.ReadAllText(path) : null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, Encoding.UTF8);

            var reload = _provider.Reload();
            if (!reload.Succeeded)
            {
                if (previous is null)
                    File.Delete(path);
                else
                    File.WriteAllText(path, previous, Encoding.UTF8);
                _provider.Reload();
                return ConfigWriteResult.Fail(reload.Snapshot, reload.Errors);
            }

            var diff = previous is null
                ? "created"
                : $"updated ({previous.Length} -> {content.Length} chars)";
            _versions.Record(fileName, content, changedBy, diff);
            // Refresh snapshot versions after record
            _provider.Reload();

            _logger.LogInformation(
                "Admin config write succeeded. File={File} By={By} Version={Version}",
                fileName,
                changedBy,
                _versions.CurrentVersion);

            return ConfigWriteResult.Ok(_provider.Current);
        }
        catch (Exception ex)
        {
            if (previous is not null)
            {
                File.WriteAllText(path, previous, Encoding.UTF8);
                _provider.Reload();
            }

            return ConfigWriteResult.Fail(_provider.Current, [ex.Message]);
        }
    }

    private string ResolveFilePath(string fileName)
    {
        if (IsPromptFile(fileName))
            return ResolvePromptPath(_provider.Current.Orchestrator.Assistant.SystemPromptFile);

        return Path.Combine(ConfigDirectory, fileName);
    }

    private string ResolvePromptPath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
            return configuredPath;

        var fromContentRoot = Path.Combine(ContentRoot, configuredPath);
        if (File.Exists(fromContentRoot) || Directory.Exists(Path.GetDirectoryName(fromContentRoot)))
            return fromContentRoot;

        return Path.Combine(Directory.GetParent(ConfigDirectory)?.FullName ?? ContentRoot, configuredPath);
    }

    private static bool IsPromptFile(string fileName) =>
        string.Equals(fileName, ConfigFileNames.SystemPrompt, StringComparison.OrdinalIgnoreCase) ||
        fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    private static bool IsOmittedSecret(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        string.Equals(value, "[REDACTED]", StringComparison.Ordinal);

    private static void RedactSecrets(OrchestratorOptions orch)
    {
        foreach (var model in orch.Models.Values)
        {
            if (string.IsNullOrEmpty(model.ApiKey))
                continue;

            if (EnvPlaceholderPattern.IsMatch(model.ApiKey))
                continue;

            model.ApiKey = "[REDACTED]";
        }
    }

    private static T CloneViaJson<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))
        ?? throw new InvalidOperationException("Clone failed.");
}
