using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.IntegrationTests.Support;
using Shouldly;

namespace Orchestrator.IntegrationTests;

public sealed class ChatEndpointTests
{
    [Fact]
    public async Task Single_agent_chat_returns_json()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "Remote work is allowed 3 days/week.", ["Policy v1"], null, null)
            ])
        });

        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", """{"request":"remote work"}""")], 1, 1),
            new RouterLlmResult("LLM rewrite must not appear.", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-1", "Sara", "employee"));

        var response = await client.PostAsJsonAsync("/v1/chat?stream=false", new
        {
            message = "What is the remote work policy?",
            locale = "en"
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("outcome").GetString().ShouldBe(TurnOutcomes.Answered);
        json.GetProperty("answer").GetString().ShouldBe("Remote work is allowed 3 days/week.");
        json.GetProperty("sources")[0].GetString().ShouldBe("Policy v1");
        agents.CalledAgents.ShouldBe(["knowledge"]);
    }

    [Fact]
    public async Task First_agent_done_is_returned_verbatim_without_chaining()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "Covered by policy.", ["HW"], null, null)]),
            ["tickets"] = new([new AgentResponse("done", "Ticket ready.", null, null, null)])
        });

        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", """{"request":"policy"}""")], 1, 1),
            new RouterLlmResult(null, [new RouterToolCall("2", "tickets", """{"request":"open ticket"}""")], 1, 1),
            new RouterLlmResult("All set.", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-2", "Omar", "employee"));

        var response = await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "policy and ticket" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("answer").GetString().ShouldBe("Covered by policy.");
        agents.CalledAgents.ShouldBe(["knowledge"]);
    }

    [Fact]
    public async Task Needs_info_outcome()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([new AgentResponse("needs_info", "Which building?", null, null, null)])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "tickets", """{"request":"laptop"}""")], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-3", "Sara", "employee"));

        var response = await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "laptop broken" });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("outcome").GetString().ShouldBe(TurnOutcomes.NeedsInfo);
        json.GetProperty("answer").GetString()!.ShouldContain("building");
    }

    [Fact]
    public async Task Hop_limit()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());

        var llm = new ScriptedRouterLlm(
            Enumerable.Range(0, 4)
                .Select(i => new RouterLlmResult(null, [new RouterToolCall($"{i}", "missing", """{"request":"x"}""")], 1, 1))
                .ToArray());

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-4", "Sara", "employee"));

        var json = await (await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "loop" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("outcome").GetString().ShouldBe(TurnOutcomes.HopLimit);
    }

    [Fact]
    public async Task Role_without_hr_access_skips_hr_tool()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["hr"] = new([new AgentResponse("done", "should not run", null, null, null)])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "hr", """{"request":"leave"}""")], 1, 1),
            new RouterLlmResult("Out of scope", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-5", "Sara", "employee"));

        var response = await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "leave balance" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        agents.CalledAgents.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Unauthorized_without_token()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(new RouterLlmResult("x", [], 1, 1));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());
        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "hi" });
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
