using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.IntegrationTests.Support;
using Shouldly;

namespace Orchestrator.IntegrationTests;

public sealed class AdminEndpointTests
{
    [Fact]
    public async Task Non_admin_is_forbidden()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(new RouterLlmResult("x", [], 1, 1));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());
        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-1", "Sara", "employee"));

        var response = await client.GetAsync("/admin/config");
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_can_read_config_and_update_quotas()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(new RouterLlmResult("x", [], 1, 1));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());
        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer",
                auth.CreateToken("admin-1", "Admin", "assistant_admin"));

        var config = await client.GetAsync("/admin/config");
        config.StatusCode.ShouldBe(HttpStatusCode.OK);

        var put = await client.PutAsJsonAsync("/admin/quotas", new
        {
            timezone = "Asia/Riyadh",
            defaultDailyRequests = 8,
            byRole = new Dictionary<string, int>(),
            exemptEmployeeIds = Array.Empty<string>(),
            countConfirmations = false,
            messageWhenExceeded = "You've used all {limit} requests for today."
        });

        put.StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = await (await client.GetAsync("/admin/quotas")).Content.ReadFromJsonAsync<JsonElement>();
        after.GetProperty("defaultDailyRequests").GetInt32().ShouldBe(8);
    }

    [Fact]
    public async Task Admin_can_put_and_get_agent()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(new RouterLlmResult("x", [], 1, 1));
        var invoker = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());
        await using var factory = new OrchestratorFactory(auth, llm, invoker);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer",
                auth.CreateToken("admin-1", "Admin", "assistant_admin"));

        var put = await client.PutAsJsonAsync("/admin/agents/facilities", new
        {
            name = "facilities",
            displayName = "Facilities",
            enabled = true,
            description = "Building requests",
            useWhen = new[] { "building" },
            doNotUseWhen = Array.Empty<string>(),
            examples = new[] { "AC is broken" },
            endpoint = "http://127.0.0.1:9/facilities/agent",
            auth = "none",
            writes = false,
            timeoutS = 30,
            retries = 0,
            allowedRoles = new[] { "*" },
            maxCallsPerRequest = 2
        });

        put.StatusCode.ShouldBe(HttpStatusCode.OK);
        var get = await client.GetAsync("/admin/agents/facilities");
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Admin_agent_test_and_routing_eval()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", "{}")], 1, 1),
            new RouterLlmResult(null, [new RouterToolCall("2", "knowledge", "{}")], 1, 1),
            new RouterLlmResult("no tool", [], 1, 1),
            new RouterLlmResult("no tool", [], 1, 1));

        var invoker = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "ok", null, null, null)])
        });

        await using var factory = new OrchestratorFactory(auth, llm, invoker);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer",
                auth.CreateToken("admin-1", "Admin", "assistant_admin"));

        var test = await client.PostAsync("/admin/agents/knowledge/test", null);
        test.StatusCode.ShouldBe(HttpStatusCode.OK);

        var eval = await client.PostAsync("/admin/routing-eval", null);
        eval.StatusCode.ShouldBe(HttpStatusCode.OK);
        var report = await eval.Content.ReadFromJsonAsync<JsonElement>();
        report.GetProperty("total").GetInt32().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Admin_versions_endpoint_lists_entries()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(new RouterLlmResult("x", [], 1, 1));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());
        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer",
                auth.CreateToken("admin-1", "Admin", "assistant_admin"));

        var versions = await client.GetAsync("/admin/config/versions");
        versions.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
