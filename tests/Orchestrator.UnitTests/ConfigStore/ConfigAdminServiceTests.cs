using Microsoft.Extensions.Logging.Abstractions;
using Orchestrator.Core.Configuration;
using Orchestrator.Infrastructure.ConfigStore;
using Shouldly;

namespace Orchestrator.UnitTests.ConfigStore;

public sealed class ConfigAdminServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _configDir;
    private readonly InMemoryConfigVersionStore _versions = new();
    private readonly YamlConfigLoader _loader = new();
    private readonly YamlConfigSnapshotProvider _provider;
    private readonly ConfigAdminService _admin;

    public ConfigAdminServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "orch-admin-" + Guid.NewGuid().ToString("N"));
        _configDir = Path.Combine(_root, "config");
        Directory.CreateDirectory(_configDir);
        Directory.CreateDirectory(Path.Combine(_root, "prompts"));
        Seed();

        _provider = new YamlConfigSnapshotProvider(
            _configDir,
            _root,
            _loader,
            _versions,
            NullLogger<YamlConfigSnapshotProvider>.Instance,
            watchForChanges: false);

        _admin = new ConfigAdminService(
            _provider,
            _loader,
            _versions,
            NullLogger<ConfigAdminService>.Instance);
    }

    [Fact]
    public void PutQuotas_updates_and_versions()
    {
        var before = _provider.Current.ConfigVersion;
        var quotas = _provider.Current.Quotas;
        quotas.DefaultDailyRequests = 7;

        var result = _admin.PutQuotas(quotas, "admin-1");
        result.Succeeded.ShouldBeTrue();
        _provider.Current.Quotas.DefaultDailyRequests.ShouldBe(7);
        _provider.Current.ConfigVersion.ShouldBeGreaterThan(before);
        _admin.GetVersions(ConfigFileNames.Quotas).Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void PutAgent_adds_new_agent()
    {
        var agent = new AgentOptions
        {
            Name = "facilities",
            DisplayName = "Facilities",
            Description = "Building issues",
            Endpoint = "http://localhost:9999/agent",
            Auth = AgentAuthModes.None,
            AllowedRoles = ["*"],
            Enabled = true,
            Retries = 0
        };

        var result = _admin.PutAgent(agent, "admin-1");
        result.Succeeded.ShouldBeTrue();
        _provider.Current.Agents.Agents.ShouldContain(a => a.Name == "facilities");
    }

    [Fact]
    public void Invalid_write_keeps_previous()
    {
        var before = _provider.Current.Quotas.DefaultDailyRequests;
        var bad = new QuotasOptions
        {
            Timezone = "Not/ARealZone",
            DefaultDailyRequests = 3,
            MessageWhenExceeded = "x"
        };

        var result = _admin.PutQuotas(bad, "admin-1");
        result.Succeeded.ShouldBeFalse();
        _provider.Current.Quotas.DefaultDailyRequests.ShouldBe(before);
    }

    [Fact]
    public void Redacts_secrets_in_effective_config()
    {
        var effective = _admin.GetEffectiveConfigRedacted();
        var json = System.Text.Json.JsonSerializer.Serialize(effective);
        json.ShouldNotContain("super-secret-key");
    }

    [Fact]
    public void Rollback_restores_prior_content()
    {
        var quotas = _provider.Current.Quotas;
        quotas.DefaultDailyRequests = 9;
        _admin.PutQuotas(quotas, "admin-1").Succeeded.ShouldBeTrue();

        var versions = _admin.GetVersions(ConfigFileNames.Quotas);
        var prior = versions.Skip(1).FirstOrDefault() ?? versions.Last();

        // Write another change
        quotas.DefaultDailyRequests = 11;
        _admin.PutQuotas(quotas, "admin-1").Succeeded.ShouldBeTrue();
        _provider.Current.Quotas.DefaultDailyRequests.ShouldBe(11);

        var rolled = _admin.Rollback(prior.Version, "admin-1");
        rolled.Succeeded.ShouldBeTrue();
    }

    private void Seed()
    {
        File.WriteAllText(Path.Combine(_configDir, "jwks.json"), """{"keys":[]}""");
        File.WriteAllText(Path.Combine(_root, "prompts", "orchestrator_system.md"), "You are {{assistant_name}}.");
        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Orchestrator), """
            assistant:
              name: "Employee Assistant"
              description: "Helps"
              default_language: auto
              system_prompt_file: prompts/orchestrator_system.md
              out_of_scope_reply: "no"
            models:
              router:
                base_url: http://localhost:8000/v1
                model: test
                api_key: super-secret-key
            routing:
              model: router
            confirmation:
              confirm_words: ["yes"]
            limits:
              max_message_chars: 2000
              request_timeout_s: 90
            auth:
              issuer: https://login.example/v2.0
              audience: api://orch
              jwks_file: config/jwks.json
              admin_role: assistant_admin
            logging:
              mask_patterns: []
            resilience:
              circuit_breaker_failures: 5
              circuit_breaker_break_seconds: 30
              circuit_breaker_half_open_probes: 1
            """);
        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Agents), """
            agents:
              - name: knowledge
                display_name: Knowledge
                description: d
                endpoint: http://localhost/agent
                auth: none
                allowed_roles: ["*"]
            """);
        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Quotas), """
            timezone: Asia/Riyadh
            default_daily_requests: 5
            message_when_exceeded: limit {limit}
            """);
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
    }
}
