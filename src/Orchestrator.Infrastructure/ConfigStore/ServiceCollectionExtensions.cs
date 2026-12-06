using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Configuration.Validators;

namespace Orchestrator.Infrastructure.ConfigStore;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestratorConfiguration(
        this IServiceCollection services,
        string configDirectory,
        string contentRoot,
        bool watchForChanges = true)
    {
        services.AddSingleton<YamlConfigLoader>();
        services.AddSingleton<IConfigVersionStore, InMemoryConfigVersionStore>();
        services.AddSingleton<IValidateOptions<OrchestratorOptions>, OrchestratorOptionsValidator>();
        services.AddSingleton<IValidateOptions<AgentsOptions>, AgentsOptionsValidator>();
        services.AddSingleton<IValidateOptions<QuotasOptions>, QuotasOptionsValidator>();

        services.AddSingleton<IConfigSnapshotProvider>(sp =>
        {
            var loader = sp.GetRequiredService<YamlConfigLoader>();
            var versions = sp.GetRequiredService<IConfigVersionStore>();
            var logger = sp.GetRequiredService<ILogger<YamlConfigSnapshotProvider>>();
            return new YamlConfigSnapshotProvider(
                configDirectory,
                contentRoot,
                loader,
                versions,
                logger,
                watchForChanges);
        });

        // IOptionsMonitor facades over the validated snapshot for consumers that prefer Options.
        services.AddSingleton<IOptionsMonitor<OrchestratorOptions>, SnapshotOptionsMonitor<OrchestratorOptions>>();
        services.AddSingleton<IOptionsMonitor<AgentsOptions>, SnapshotOptionsMonitor<AgentsOptions>>();
        services.AddSingleton<IOptionsMonitor<QuotasOptions>, SnapshotOptionsMonitor<QuotasOptions>>();

        services.AddSingleton<IConfigAdminService, ConfigAdminService>();

        return services;
    }
}

/// <summary>
/// Exposes the latest validated snapshot through <see cref="IOptionsMonitor{TOptions}"/>.
/// </summary>
internal sealed class SnapshotOptionsMonitor<TOptions> : IOptionsMonitor<TOptions>
    where TOptions : class
{
    private readonly IConfigSnapshotProvider _provider;

    public SnapshotOptionsMonitor(IConfigSnapshotProvider provider)
    {
        _provider = provider;
    }

    public TOptions CurrentValue => Get(Options.DefaultName);

    public TOptions Get(string? name) => Select(_provider.Current);

    public IDisposable? OnChange(Action<TOptions, string?> listener) =>
        // Hot reload is handled by YamlConfigSnapshotProvider; polling OnChange is not required for M1.
        // Admin reload will update Current before the next request reads it.
        NullDisposable.Instance;

    private static TOptions Select(ValidatedConfigSnapshot snapshot)
    {
        if (typeof(TOptions) == typeof(OrchestratorOptions))
            return (TOptions)(object)snapshot.Orchestrator;
        if (typeof(TOptions) == typeof(AgentsOptions))
            return (TOptions)(object)snapshot.Agents;
        if (typeof(TOptions) == typeof(QuotasOptions))
            return (TOptions)(object)snapshot.Quotas;

        throw new InvalidOperationException($"Unsupported options type {typeof(TOptions).Name}.");
    }

    private sealed class NullDisposable : IDisposable
    {
        public static readonly NullDisposable Instance = new();
        public void Dispose() { }
    }
}
