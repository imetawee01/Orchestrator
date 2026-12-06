using Orchestrator.Core.Configuration;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Orchestrator.Infrastructure.ConfigStore;

/// <summary>
/// Loads strongly typed options from YAML files under the config directory.
/// Resolves <c>${ENV:NAME}</c> placeholders before deserialization.
/// </summary>
public sealed class YamlConfigLoader
{
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public OrchestratorOptions LoadOrchestrator(string filePath) =>
        Load<OrchestratorOptions>(filePath);

    public AgentsOptions LoadAgents(string filePath) =>
        Load<AgentsOptions>(filePath);

    public QuotasOptions LoadQuotas(string filePath) =>
        Load<QuotasOptions>(filePath);

    public string LoadText(string filePath)
    {
        var raw = File.ReadAllText(filePath);
        return EnvPlaceholderResolver.Resolve(raw);
    }

    public T Load<T>(string filePath)
    {
        var raw = File.ReadAllText(filePath);
        var resolved = EnvPlaceholderResolver.Resolve(raw);
        var result = _deserializer.Deserialize<T>(resolved);
        if (result is null)
            throw new InvalidOperationException($"Failed to deserialize '{filePath}' as {typeof(T).Name}.");
        return result;
    }

    public string Serialize<T>(T value)
    {
        var serializer = new SerializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
            .Build();
        return serializer.Serialize(value);
    }
}
