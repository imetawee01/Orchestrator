using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Configuration.Validators;

namespace Orchestrator.Infrastructure.ConfigStore;

public sealed class YamlConfigSnapshotProvider : IConfigSnapshotProvider, IDisposable
{
    private readonly string _configDirectory;
    private readonly string _contentRoot;
    private readonly YamlConfigLoader _loader;
    private readonly IConfigVersionStore _versions;
    private readonly ILogger<YamlConfigSnapshotProvider> _logger;
    private readonly object _gate = new();
    private readonly FileSystemWatcher? _watcher;
    private ValidatedConfigSnapshot _current;
    private CancellationTokenSource? _debounceCts;

    public YamlConfigSnapshotProvider(
        string configDirectory,
        string contentRoot,
        YamlConfigLoader loader,
        IConfigVersionStore versions,
        ILogger<YamlConfigSnapshotProvider> logger,
        bool watchForChanges = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRoot);

        _configDirectory = Path.GetFullPath(configDirectory);
        _contentRoot = Path.GetFullPath(contentRoot);
        _loader = loader;
        _versions = versions;
        _logger = logger;

        var initial = LoadAndValidate();
        if (!initial.Succeeded)
        {
            throw new OptionsValidationException(
                nameof(ValidatedConfigSnapshot),
                typeof(ValidatedConfigSnapshot),
                initial.Errors);
        }

        _current = initial.Snapshot;
        RecordInitialVersions(_current);

        if (watchForChanges && Directory.Exists(_configDirectory))
        {
            _watcher = new FileSystemWatcher(_configDirectory)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                Filter = "*.*",
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnConfigFileChanged;
            _watcher.Created += OnConfigFileChanged;
            _watcher.Renamed += OnConfigFileChanged;
        }
    }

    public string ConfigDirectory => _configDirectory;

    public string ContentRoot => _contentRoot;

    public ValidatedConfigSnapshot Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public ConfigReloadResult Reload()
    {
        lock (_gate)
        {
            var result = LoadAndValidate();
            if (!result.Succeeded)
            {
                _logger.LogWarning(
                    "Config reload rejected; keeping previous valid config. Errors: {Errors}",
                    string.Join("; ", result.Errors));
                return ConfigReloadResult.Fail(_current, result.Errors);
            }

            RecordFileVersions(result.Snapshot, changedBy: "reload");
            _current = WithLatestVersions(result.Snapshot);
            _logger.LogInformation(
                "Config reloaded successfully. ConfigVersion={ConfigVersion}, PromptVersion={PromptVersion}",
                _current.ConfigVersion,
                _current.PromptVersion);
            return ConfigReloadResult.Ok(_current);
        }
    }

    private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsWatchedFile(e.Name))
            return;

        // Debounce bursty editor/fs events.
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _debounceCts, cts);
        previous?.Cancel();
        previous?.Dispose();

        _ = DebouncedReloadAsync(cts.Token);
    }

    private async Task DebouncedReloadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            Reload();
        }
        catch (OperationCanceledException)
        {
            // newer event superseded this one
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error during config hot reload.");
        }
    }

    private static bool IsWatchedFile(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        return ConfigFileNames.YamlFiles.Any(f =>
                   string.Equals(f, name, StringComparison.OrdinalIgnoreCase)) ||
               name.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
    }

    private LoadAttempt LoadAndValidate()
    {
        var errors = new List<string>();

        OrchestratorOptions orchestrator;
        AgentsOptions agents;
        QuotasOptions quotas;
        string promptTemplate;

        try
        {
            orchestrator = _loader.LoadOrchestrator(Path.Combine(_configDirectory, ConfigFileNames.Orchestrator));
        }
        catch (Exception ex)
        {
            return LoadAttempt.Fail([$"Failed to load {ConfigFileNames.Orchestrator}: {ex.Message}"]);
        }

        try
        {
            agents = _loader.LoadAgents(Path.Combine(_configDirectory, ConfigFileNames.Agents));
        }
        catch (Exception ex)
        {
            return LoadAttempt.Fail([$"Failed to load {ConfigFileNames.Agents}: {ex.Message}"]);
        }

        try
        {
            quotas = _loader.LoadQuotas(Path.Combine(_configDirectory, ConfigFileNames.Quotas));
        }
        catch (Exception ex)
        {
            return LoadAttempt.Fail([$"Failed to load {ConfigFileNames.Quotas}: {ex.Message}"]);
        }

        var promptPath = ResolvePromptPath(orchestrator.Assistant.SystemPromptFile);
        try
        {
            promptTemplate = File.ReadAllText(promptPath);
        }
        catch (Exception ex)
        {
            return LoadAttempt.Fail([$"Failed to load system prompt '{promptPath}': {ex.Message}"]);
        }

        var orchResult = new OrchestratorOptionsValidator().Validate(null, orchestrator);
        if (orchResult.Failed)
            errors.AddRange(orchResult.Failures!);

        var agentsResult = new AgentsOptionsValidator().Validate(null, agents);
        if (agentsResult.Failed)
            errors.AddRange(agentsResult.Failures!);

        var quotasResult = new QuotasOptionsValidator().Validate(null, quotas);
        if (quotasResult.Failed)
            errors.AddRange(quotasResult.Failures!);

        if (errors.Count > 0)
            return LoadAttempt.Fail(errors);

        // Version bump: record each file content hash change via version store on successful load.
        // For reload paths, caller already holds the lock; Record is thread-safe.
        var configVersion = Math.Max(1, _versions.CurrentVersion);
        var promptVersion = Math.Max(0, _versions.CurrentPromptVersion);

        var snapshot = new ValidatedConfigSnapshot
        {
            Orchestrator = orchestrator,
            Agents = agents,
            Quotas = quotas,
            SystemPromptTemplate = promptTemplate,
            ConfigVersion = configVersion,
            PromptVersion = promptVersion,
            LoadedAt = DateTimeOffset.UtcNow
        };

        return LoadAttempt.Ok(snapshot);
    }

    private void RecordInitialVersions(ValidatedConfigSnapshot snapshot)
    {
        RecordFileVersions(snapshot, changedBy: "startup");
        lock (_gate)
        {
            _current = WithLatestVersions(snapshot);
        }
    }

    private void RecordFileVersions(ValidatedConfigSnapshot snapshot, string changedBy)
    {
        void RecordIfExists(string fileName, string path)
        {
            if (!File.Exists(path))
                return;
            var content = File.ReadAllText(path);
            _versions.Record(fileName, content, changedBy);
        }

        RecordIfExists(ConfigFileNames.Orchestrator, Path.Combine(_configDirectory, ConfigFileNames.Orchestrator));
        RecordIfExists(ConfigFileNames.Agents, Path.Combine(_configDirectory, ConfigFileNames.Agents));
        RecordIfExists(ConfigFileNames.Quotas, Path.Combine(_configDirectory, ConfigFileNames.Quotas));

        var promptPath = ResolvePromptPath(snapshot.Orchestrator.Assistant.SystemPromptFile);
        RecordIfExists(ConfigFileNames.SystemPrompt, promptPath);
    }

    private ValidatedConfigSnapshot WithLatestVersions(ValidatedConfigSnapshot snapshot) =>
        new()
        {
            Orchestrator = snapshot.Orchestrator,
            Agents = snapshot.Agents,
            Quotas = snapshot.Quotas,
            SystemPromptTemplate = snapshot.SystemPromptTemplate,
            ConfigVersion = _versions.CurrentVersion,
            PromptVersion = _versions.CurrentPromptVersion,
            LoadedAt = snapshot.LoadedAt
        };

    private string ResolvePromptPath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
            return configuredPath;

        var fromContentRoot = Path.Combine(_contentRoot, configuredPath);
        if (File.Exists(fromContentRoot))
            return fromContentRoot;

        // Also allow prompts next to config/ sibling (repo layout).
        var sibling = Path.Combine(Directory.GetParent(_configDirectory)?.FullName ?? _contentRoot, configuredPath);
        return sibling;
    }

    public void Dispose()
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        if (_watcher is not null)
        {
            _watcher.Changed -= OnConfigFileChanged;
            _watcher.Created -= OnConfigFileChanged;
            _watcher.Renamed -= OnConfigFileChanged;
            _watcher.Dispose();
        }
    }

    private sealed record LoadAttempt(bool Succeeded, ValidatedConfigSnapshot Snapshot, IReadOnlyList<string> Errors)
    {
        private static readonly ValidatedConfigSnapshot EmptyPlaceholder = new()
        {
            Orchestrator = new OrchestratorOptions(),
            Agents = new AgentsOptions(),
            Quotas = new QuotasOptions(),
            SystemPromptTemplate = string.Empty,
            ConfigVersion = 0,
            PromptVersion = 0,
            LoadedAt = DateTimeOffset.MinValue
        };

        public static LoadAttempt Ok(ValidatedConfigSnapshot snapshot) => new(true, snapshot, []);

        public static LoadAttempt Fail(IReadOnlyList<string> errors) => new(false, EmptyPlaceholder, errors);
    }
}
