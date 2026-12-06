using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.IntegrationTests.Support;
using Shouldly;

namespace Orchestrator.IntegrationTests;

public sealed class StreamingAndFeedbackTests
{
    [Fact]
    public async Task Chat_stream_emits_status_token_and_done()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "Remote work is allowed.", ["Policy v1"], null, null)
            ])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", """{"request":"policy"}""")], 1, 1),
            new RouterLlmResult("Remote work is allowed.", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-s1", "Sara", "employee"));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat")
        {
            Content = JsonContent.Create(new { message = "What is the remote work policy?" })
        };

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");

        var body = await response.Content.ReadAsStringAsync();
        body.ShouldContain("event: status");
        body.ShouldContain("event: token");
        body.ShouldContain("event: done");
        body.ShouldContain("knowledge");
        body.ShouldContain("Remote work");
    }

    [Fact]
    public async Task Chat_stream_emits_confirmation_event()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("needs_confirmation", "Confirm?", null, "a1", "Ticket draft")
            ])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "tickets", """{"request":"laptop"}""")], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-s2", "Omar", "employee"));

        using var response = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Post, "/v1/chat")
            {
                Content = JsonContent.Create(new { message = "laptop broken" })
            },
            HttpCompletionOption.ResponseHeadersRead);

        var body = await response.Content.ReadAsStringAsync();
        body.ShouldContain("event: confirmation");
        body.ShouldContain("a1");
        body.ShouldContain("event: done");
    }

    [Fact]
    public async Task Feedback_accepted_for_own_turn()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "Answer.", ["S"], null, null)])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", """{"request":"x"}""")], 1, 1),
            new RouterLlmResult("Answer.", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-f1", "Sara", "employee"));

        var chat = await (await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "policy?" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var turnId = chat.GetProperty("turn_id").GetGuid();

        var feedback = await client.PostAsJsonAsync("/v1/feedback", new
        {
            turn_id = turnId,
            rating = 1,
            comment = "Helpful"
        });

        feedback.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payload = await feedback.Content.ReadFromJsonAsync<JsonElement>();
        payload.GetProperty("turn_id").GetGuid().ShouldBe(turnId);
    }

    [Fact]
    public async Task Feedback_rejects_unknown_turn()
    {
        using var auth = new TestAuth();
        var llm = new ScriptedRouterLlm(new RouterLlmResult("x", [], 1, 1));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());
        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-f2", "Sara", "employee"));

        var response = await client.PostAsJsonAsync("/v1/feedback", new
        {
            turn_id = Guid.NewGuid(),
            rating = -1
        });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Stream_false_still_returns_json()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "OK", null, null, null)])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", """{"request":"x"}""")], 1, 1),
            new RouterLlmResult("OK", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-s3", "Sara", "employee"));

        using var response = await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "hi" });
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("answer").GetString().ShouldBe("OK");
    }
}
