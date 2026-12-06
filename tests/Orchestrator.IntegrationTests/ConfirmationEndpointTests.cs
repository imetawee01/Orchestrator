using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.IntegrationTests.Support;
using Shouldly;

namespace Orchestrator.IntegrationTests;

public sealed class ConfirmationEndpointTests
{
    [Fact]
    public async Task Draft_confirm_done_round_trip_via_chat()
    {
        using var auth = new TestAuth();
        var token = auth.CreateToken("emp-c1", "Sara", "employee");

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse(
                    "needs_confirmation",
                    "Please confirm ticket creation.",
                    null,
                    "act-1",
                    "Ticket: Laptop broken"),
                new AgentResponse("done", "Ticket T-99 created.", null, null, null)
            ])
        });

        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "tickets", """{"request":"broken laptop"}""")], 1, 1),
            new RouterLlmResult(null, [new RouterToolCall("2", "tickets", """{"request":"confirm"}""")], 1, 1),
            new RouterLlmResult("Ticket T-99 created.", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var draftResponse = await client.PostAsJsonAsync("/v1/chat?stream=false", new
        {
            message = "My laptop won't turn on"
        });
        draftResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var draft = await draftResponse.Content.ReadFromJsonAsync<JsonElement>();
        draft.GetProperty("outcome").GetString().ShouldBe(TurnOutcomes.NeedsConfirmation);
        draft.GetProperty("confirmation").GetProperty("action_id").GetString().ShouldBe("act-1");
        var sessionId = draft.GetProperty("session_id").GetGuid();
        var remainingAfterDraft = draft.GetProperty("remaining_quota").GetInt32();

        var confirmResponse = await client.PostAsJsonAsync("/v1/chat?stream=false", new
        {
            message = "yes",
            session_id = sessionId
        });
        confirmResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var confirmed = await confirmResponse.Content.ReadFromJsonAsync<JsonElement>();
        confirmed.GetProperty("outcome").GetString().ShouldBe(TurnOutcomes.Answered);
        confirmed.GetProperty("answer").GetString()!.ShouldContain("T-99");
        confirmed.GetProperty("remaining_quota").GetInt32().ShouldBe(remainingAfterDraft);

        agents.CalledAgents.ShouldBe(["tickets", "tickets"]);
    }

    [Fact]
    public async Task Confirm_button_payload_round_trip()
    {
        using var auth = new TestAuth();
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("needs_confirmation", "Confirm?", null, "btn-1", "Draft"),
                new AgentResponse("done", "Created.", null, null, null)
            ])
        });
        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "tickets", """{"request":"x"}""")], 1, 1),
            new RouterLlmResult(null, [new RouterToolCall("2", "tickets", """{"request":"confirm"}""")], 1, 1),
            new RouterLlmResult("Created.", [], 1, 1));

        await using var factory = new OrchestratorFactory(auth, llm, agents);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-c2", "Omar", "employee"));

        var draft = await (await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "create ticket" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = draft.GetProperty("session_id").GetGuid();

        var confirmed = await (await client.PostAsJsonAsync("/v1/chat?stream=false", new
        {
            message = """{"confirm_action_id":"btn-1"}""",
            session_id = sessionId
        })).Content.ReadFromJsonAsync<JsonElement>();

        confirmed.GetProperty("outcome").GetString().ShouldBe(TurnOutcomes.Answered);
        confirmed.GetProperty("answer").GetString()!.ShouldContain("Created");
    }
}
