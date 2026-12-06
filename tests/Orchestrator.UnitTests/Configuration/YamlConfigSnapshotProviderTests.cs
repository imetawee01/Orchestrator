using Microsoft.Extensions.Logging.Abstractions;
using Orchestrator.Infrastructure.ConfigStore;
using Shouldly;

namespace Orchestrator.UnitTests.Configuration;

public sealed class YamlConfigSnapshotProviderTests : IDisposable
{
    private readonly string _root;
    private readonly string _configDir;
    private readonly string _promptsDir;

    public YamlConfigSnapshotProviderTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "orch-cfg-" + Guid.NewGuid().ToString("N"));
        _configDir = Path.Combine(_root, "config");
        _promptsDir = Path.Combine(_root, "prompts");
        Directory.CreateDirectory(_configDir);
        Directory.CreateDirectory(_promptsDir);
        SeedValidConfig();
    }

    [Fact]
    public void Loads_valid_repo_shaped_config()
    {
        using var provider = CreateProvider(watch: false);
        var snap = provider.Current;

        snap.Orchestrator.Assistant.Name.ShouldBe("Employee Assistant");
        snap.Agents.Agents.Count.ShouldBe(3);
        snap.Agents.Agents.Count(a => a.Enabled).ShouldBe(2);
        snap.Quotas.Timezone.ShouldBe("Asia/Riyadh");
        snap.Quotas.DefaultDailyRequests.ShouldBe(5);
        snap.SystemPromptTemplate.ShouldContain("{{assistant_name}}");
        snap.ConfigVersion.ShouldBeGreaterThan(0);
        snap.PromptVersion.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Resolves_env_placeholders_in_yaml()
    {
        Environment.SetEnvironmentVariable("ORCH_UNIT_VLLM_KEY", "from-env");
        try
        {
            var orchPath = Path.Combine(_configDir, ConfigFileNames.Orchestrator);
            var text = File.ReadAllText(orchPath)
                .Replace("api_key: ${ENV:VLLM_API_KEY}", "api_key: ${ENV:ORCH_UNIT_VLLM_KEY}", StringComparison.Ordinal);
            File.WriteAllText(orchPath, text);

            using var provider = CreateProvider(watch: false);
            provider.Current.Orchestrator.Models["router"].ApiKey.ShouldBe("from-env");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ORCH_UNIT_VLLM_KEY", null);
        }
    }

    [Fact]
    public void Invalid_reload_keeps_previous_config()
    {
        using var provider = CreateProvider(watch: false);
        var before = provider.Current;
        var beforeName = before.Orchestrator.Assistant.Name;
        var beforeVersion = before.ConfigVersion;

        File.WriteAllText(
            Path.Combine(_configDir, ConfigFileNames.Orchestrator),
            """
            assistant:
              name: ""
              description: x
              default_language: auto
              system_prompt_file: prompts/orchestrator_system.md
              out_of_scope_reply: x
            models: {}
            routing:
              model: router
            confirmation:
              confirm_words: []
            limits: {}
            auth:
              issuer: x
              audience: y
            logging:
              mask_patterns: []
            resilience: {}
            """);

        var result = provider.Reload();
        result.Succeeded.ShouldBeFalse();
        result.Errors.Count.ShouldBeGreaterThan(0);
        provider.Current.Orchestrator.Assistant.Name.ShouldBe(beforeName);
        provider.Current.ConfigVersion.ShouldBe(beforeVersion);
    }

    [Fact]
    public void Valid_reload_updates_snapshot()
    {
        using var provider = CreateProvider(watch: false);
        var beforeVersion = provider.Current.ConfigVersion;

        var orchPath = Path.Combine(_configDir, ConfigFileNames.Orchestrator);
        var text = File.ReadAllText(orchPath)
            .Replace("name: \"Employee Assistant\"", "name: \"Updated Assistant\"", StringComparison.Ordinal);
        File.WriteAllText(orchPath, text);

        var result = provider.Reload();
        result.Succeeded.ShouldBeTrue();
        provider.Current.Orchestrator.Assistant.Name.ShouldBe("Updated Assistant");
        provider.Current.ConfigVersion.ShouldBeGreaterThan(beforeVersion);
    }

    [Fact]
    public void Startup_fails_on_invalid_config()
    {
        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Agents), "agents: []\n");
        // Empty agents list is allowed by validator; break with bad name instead.
        File.WriteAllText(
            Path.Combine(_configDir, ConfigFileNames.Agents),
            """
            agents:
              - name: "BAD"
                display_name: X
                description: d
                endpoint: http://localhost/agent
                auth: none
                allowed_roles: ["*"]
            """);

        Should.Throw<Exception>(() => CreateProvider(watch: false));
    }

    [Fact]
    public void Version_store_keeps_last_20_per_file()
    {
        var store = new InMemoryConfigVersionStore();
        for (var i = 0; i < 25; i++)
            store.Record(ConfigFileNames.Agents, $"content-{i}", "tester");

        var versions = store.GetVersions(ConfigFileNames.Agents);
        versions.Count.ShouldBe(InMemoryConfigVersionStore.MaxVersionsPerFile);
        versions.Min(v => v.Version).ShouldBe(6); // 1..25 kept 6..25
    }

    private YamlConfigSnapshotProvider CreateProvider(bool watch) =>
        new(
            _configDir,
            _root,
            new YamlConfigLoader(),
            new InMemoryConfigVersionStore(),
            NullLogger<YamlConfigSnapshotProvider>.Instance,
            watchForChanges: watch);

    private void SeedValidConfig()
    {
        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Orchestrator), """
            assistant:
              name: "Employee Assistant"
              description: "Helps employees with company policies and IT/support tickets."
              default_language: auto
              system_prompt_file: prompts/orchestrator_system.md
              out_of_scope_reply: "I can help with company policies."
            models:
              router:
                base_url: http://localhost:8000/v1
                model: test-model
                temperature: 0
                max_tokens: 800
                timeout_s: 60
                api_key: ${ENV:VLLM_API_KEY}
            routing:
              model: router
              max_tool_hops: 4
              parallel_tool_calls: false
              max_history_turns: 10
              max_context_tokens: 12000
              max_tool_output_chars: 4000
            confirmation:
              confirm_words: ["yes", "confirm", "نعم"]
              pending_action_ttl_minutes: 10
            limits:
              max_message_chars: 2000
              one_request_in_flight_per_employee: true
              request_timeout_s: 90
            auth:
              issuer: https://login.example/v2.0
              audience: api://orch
              jwks_url: null
              jwks_file: config/jwks.json
              employee_id_claim: oid
              display_name_claim: name
              roles_claim: roles
              admin_role: assistant_admin
            logging:
              store_message_text: true
              mask_patterns:
                - name: saudi_national_id
                  regex: '\b[12]\d{9}\b'
                  replace_with: '[ID]'
            resilience:
              circuit_breaker_failures: 5
              circuit_breaker_break_seconds: 30
              circuit_breaker_half_open_probes: 1
            """);

        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Agents), """
            agents:
              - name: knowledge
                display_name: Knowledge Agent
                enabled: true
                description: Policies and documents. Read-only.
                use_when: ["what is the policy"]
                do_not_use_when: ["tickets"]
                examples: ["What is the remote work policy?"]
                endpoint: http://knowledge-agent.internal/agent
                auth: forward_user_token
                writes: false
                timeout_s: 30
                retries: 1
                allowed_roles: ["*"]
                max_calls_per_request: 2
              - name: tickets
                display_name: Ticketing Agent
                enabled: true
                description: IT tickets. Writes require confirmation.
                use_when: ["problem"]
                do_not_use_when: ["policy"]
                examples: ["My laptop won't turn on"]
                endpoint: http://ticket-agent.internal/agent
                auth: forward_user_token
                writes: true
                timeout_s: 45
                retries: 0
                allowed_roles: ["*"]
                max_calls_per_request: 2
              - name: hr
                display_name: HR Agent
                enabled: false
                description: Leave and letters.
                use_when: ["leave"]
                do_not_use_when: ["IT"]
                examples: ["I need a salary certificate"]
                endpoint: http://hr-agent.internal/agent
                auth: forward_user_token
                writes: true
                timeout_s: 45
                retries: 0
                allowed_roles: ["employee", "manager"]
                max_calls_per_request: 2
            """);

        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Quotas), """
            timezone: Asia/Riyadh
            default_daily_requests: 5
            by_role:
              manager: 10
              it_support: 20
            exempt_employee_ids: []
            count_confirmations: false
            message_when_exceeded: >
              You've used all {limit} requests for today. Your quota resets at midnight.
            """);

        File.WriteAllText(Path.Combine(_promptsDir, "orchestrator_system.md"), """
            You are {{assistant_name}}. {{assistant_description}}
            Today is {{today}}. You are talking to {{employee_display_name}}.
            Remaining quota: {{remaining_quota}}. Roles: {{employee_roles}}.
            If no tool fits, reply: {{out_of_scope_reply}}
            """);

        File.WriteAllText(Path.Combine(_configDir, "jwks.json"), """{"keys":[]}""");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // best-effort cleanup
        }
    }
}
