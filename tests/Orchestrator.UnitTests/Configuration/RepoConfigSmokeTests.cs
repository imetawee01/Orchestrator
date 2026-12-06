using Microsoft.Extensions.Logging.Abstractions;
using Orchestrator.Infrastructure.ConfigStore;
using Shouldly;

namespace Orchestrator.UnitTests.Configuration;

public sealed class RepoConfigSmokeTests
{
    [Fact]
    public void Loads_checked_in_config_directory()
    {
        var root = FindRepoRoot();
        root.ShouldNotBeNull();

        using var provider = new YamlConfigSnapshotProvider(
            Path.Combine(root!, "config"),
            root!,
            new YamlConfigLoader(),
            new InMemoryConfigVersionStore(),
            NullLogger<YamlConfigSnapshotProvider>.Instance,
            watchForChanges: false);

        var snap = provider.Current;
        snap.Orchestrator.Assistant.Name.ShouldBe("Employee Assistant");
        snap.Agents.Agents.Select(a => a.Name).ShouldBe(["knowledge", "tickets", "hr"]);
        snap.Quotas.DefaultDailyRequests.ShouldBe(5);
        snap.SystemPromptTemplate.ShouldContain("Never answer from your own knowledge");
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ORCHESTRATOR_SPEC.md")) &&
                Directory.Exists(Path.Combine(dir.FullName, "config")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
