using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.IntegrationTests.Support;

public sealed class OrchestratorFactory : WebApplicationFactory<Program>
{
    private readonly string _root;
    private readonly TestAuth _auth;
    private readonly IRouterLlm _llm;
    private readonly IAgentInvoker _agents;

    public OrchestratorFactory(TestAuth auth, IRouterLlm llm, IAgentInvoker agents)
    {
        _auth = auth;
        _llm = llm;
        _agents = agents;
        _root = Path.Combine(Path.GetTempPath(), "orch-integ-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "config"));
        Directory.CreateDirectory(Path.Combine(_root, "prompts"));
        SeedConfig();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConfigDirectory", Path.Combine(_root, "config"));
        builder.UseSetting("Config:Watch", "false");
        builder.UseSetting("Redis:UseInMemory", "true");
        builder.UseSetting("Persistence:UseInMemory", "true");
        builder.UseSetting("HealthChecks:SkipRouterModel", "true");
        builder.UseSetting("Auth:ManageLocalJwks", "false");
        builder.UseContentRoot(_root);
        builder.UseEnvironment("Development");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IRouterLlm>();
            services.RemoveAll<IAgentInvoker>();
            services.AddSingleton(_llm);
            services.AddSingleton(_agents);

            var versions = new InMemoryConfigVersionStore();
            var loader = new YamlConfigLoader();
            var provider = new YamlConfigSnapshotProvider(
                Path.Combine(_root, "config"),
                _root,
                loader,
                versions,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<YamlConfigSnapshotProvider>.Instance,
                watchForChanges: false);

            services.RemoveAll<IConfigVersionStore>();
            services.AddSingleton<IConfigVersionStore>(versions);
            services.RemoveAll<IConfigSnapshotProvider>();
            services.AddSingleton<IConfigSnapshotProvider>(provider);
            services.RemoveAll<IConfigAdminService>();
            services.AddSingleton<IConfigAdminService>(_ =>
                new ConfigAdminService(
                    provider,
                    loader,
                    versions,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfigAdminService>.Instance));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
            return;

        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }
        catch
        {
            // ignore
        }
    }

    private void SeedConfig()
    {
        File.WriteAllText(Path.Combine(_root, "config", "jwks.json"), _auth.CreateJwksJson());
        File.WriteAllText(Path.Combine(_root, "prompts", "orchestrator_system.md"),
            "You are {{assistant_name}}. {{out_of_scope_reply}}");

        File.WriteAllText(Path.Combine(_root, "config", ConfigFileNames.Orchestrator), $"""
            assistant:
              name: "Employee Assistant"
              description: "Helps employees"
              default_language: auto
              system_prompt_file: prompts/orchestrator_system.md
              out_of_scope_reply: "Out of scope"
            models:
              router:
                base_url: http://127.0.0.1:9/v1
                model: mock
                temperature: 0
                max_tokens: 200
                timeout_s: 30
            routing:
              model: router
              max_tool_hops: 4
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
              issuer: {_auth.Issuer}
              audience: {_auth.Audience}
              jwks_file: config/jwks.json
              employee_id_claim: oid
              display_name_claim: name
              roles_claim: roles
              admin_role: assistant_admin
            logging:
              store_message_text: true
              mask_patterns: []
            resilience:
              circuit_breaker_failures: 5
              circuit_breaker_break_seconds: 30
              circuit_breaker_half_open_probes: 1
            """);

        File.WriteAllText(Path.Combine(_root, "config", ConfigFileNames.Agents), """
            agents:
              - name: knowledge
                display_name: Knowledge
                enabled: true
                description: Policies
                endpoint: http://127.0.0.1:9/knowledge/agent
                auth: none
                writes: false
                timeout_s: 5
                retries: 0
                allowed_roles: ["*"]
                max_calls_per_request: 2
              - name: tickets
                display_name: Tickets
                enabled: true
                description: Tickets
                endpoint: http://127.0.0.1:9/tickets/agent
                auth: none
                writes: true
                timeout_s: 5
                retries: 0
                allowed_roles: ["*"]
                max_calls_per_request: 2
              - name: hr
                display_name: HR
                enabled: true
                description: HR
                endpoint: http://127.0.0.1:9/hr/agent
                auth: none
                writes: true
                timeout_s: 5
                retries: 0
                allowed_roles: ["manager"]
                max_calls_per_request: 2
            """);

        File.WriteAllText(Path.Combine(_root, "config", ConfigFileNames.Quotas), """
            timezone: Asia/Riyadh
            default_daily_requests: 50
            by_role: {}
            exempt_employee_ids: []
            count_confirmations: false
            message_when_exceeded: "You've used all {limit} requests for today."
            """);
    }
}

internal sealed class ScriptedRouterLlm : IRouterLlm
{
    private readonly Queue<RouterLlmResult> _queue;
    public ScriptedRouterLlm(params RouterLlmResult[] results) => _queue = new(results);

    public Task<RouterLlmResult> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<AgentToolSchema> tools,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_queue.Count > 0
            ? _queue.Dequeue()
            : new RouterLlmResult("done", [], 1, 1));
}

internal sealed class ScriptedAgentInvoker : IAgentInvoker
{
    private readonly Dictionary<string, Queue<AgentResponse>> _map;
    public List<string> CalledAgents { get; } = [];

    public ScriptedAgentInvoker(Dictionary<string, Queue<AgentResponse>> map) => _map = map;

    public Task<AgentResponse> InvokeAsync(
        AgentOptions agent,
        AgentRequest request,
        string? userAccessToken,
        CancellationToken cancellationToken = default)
    {
        CalledAgents.Add(agent.Name);
        if (_map.TryGetValue(agent.Name, out var q) && q.Count > 0)
            return Task.FromResult(q.Dequeue());
        return Task.FromResult(AgentResponse.Error("missing script"));
    }
}
