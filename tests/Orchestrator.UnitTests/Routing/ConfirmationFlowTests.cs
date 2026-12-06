using Orchestrator.Core.Auth;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Masking;
using Orchestrator.Core.Quotas;
using Orchestrator.Core.Routing;
using Orchestrator.Core.Sessions;
using Orchestrator.Infrastructure.Redis;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class ConfirmationFlowTests
{
    [Fact]
    public async Task Draft_then_confirm_then_done()
    {
        var sessions = new InMemorySessionStore();
        var pendingStore = new InMemoryPendingActionStore();
        var quotas = new InMemoryQuotaStore();

        // Turn 1: draft
        var llm1 = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"laptop screen broken"}"""));
        var agents1 = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse(
                    "needs_confirmation",
                    "I can create this ticket. Please confirm.",
                    null,
                    "a1",
                    "Ticket: Laptop screen broken, category Hardware")
            ])
        });

        var loop = CreateLoop(llm1, agents1, sessions, pendingStore, quotas);
        var config = CreateConfig();
        var draft = await loop.RunAsync(config, CreateRequest("My laptop screen is broken"));

        draft.Outcome.ShouldBe(TurnOutcomes.NeedsConfirmation);
        draft.Confirmation.ShouldNotBeNull();
        draft.Confirmation!.ActionId.ShouldBe("a1");
        draft.Confirmation.Agent.ShouldBe("tickets");
        draft.RemainingQuota.ShouldBe(49); // 50-1

        var stored = await pendingStore.GetAsync(draft.SessionId);
        stored.ShouldNotBeNull();
        stored!.ActionId.ShouldBe("a1");

        // Turn 2: confirm with word "yes" — should not consume quota
        var llm2 = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"confirm ticket","confirmed_action_id":"a1"}"""),
            Text("Ticket T-42 created."));
        var agents2 = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("done", "Ticket T-42 created.", null, null, null)
            ])
        });

        loop = CreateLoop(llm2, agents2, sessions, pendingStore, quotas);
        var confirmed = await loop.RunAsync(
            config,
            new RoutingRequest(
                new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                "yes",
                draft.SessionId,
                "en",
                false));

        confirmed.Outcome.ShouldBe(TurnOutcomes.Answered);
        confirmed.IsConfirmation.ShouldBeTrue();
        confirmed.Answer.ShouldContain("T-42");
        confirmed.RemainingQuota.ShouldBe(49); // unchanged
        agents2.Calls.Count.ShouldBe(1);
        agents2.Calls[0].Request.ConfirmedActionId.ShouldBe("a1");
        (await pendingStore.GetAsync(draft.SessionId)).ShouldBeNull();
    }

    [Fact]
    public async Task Confirm_button_payload_works()
    {
        var sessions = new InMemorySessionStore();
        var pendingStore = new InMemoryPendingActionStore();
        var sessionId = Guid.NewGuid();
        await pendingStore.SetAsync(
            sessionId,
            new PendingAction("tickets", "a9", "Draft summary", DateTimeOffset.UtcNow),
            TimeSpan.FromMinutes(10));

        var llm = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"confirm"}"""),
            Text("Done."));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([new AgentResponse("done", "Created.", null, null, null)])
        });

        var result = await CreateLoop(llm, agents, sessions, pendingStore, new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    """{"confirm_action_id":"a9"}""",
                    sessionId,
                    "en",
                    false));

        result.IsConfirmation.ShouldBeTrue();
        agents.Calls[0].Request.ConfirmedActionId.ShouldBe("a9");
        result.Outcome.ShouldBe(TurnOutcomes.Answered);
    }

    [Fact]
    public async Task Forged_confirmed_action_id_is_stripped_on_non_confirm_turn()
    {
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("needs_confirmation", "Confirm?", null, "real-id", "draft")
            ])
        });
        var llm = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"create","confirmed_action_id":"forged-id"}"""));

        var result = await CreateLoop(llm, agents)
            .RunAsync(CreateConfig(), CreateRequest("open a ticket"));

        result.Outcome.ShouldBe(TurnOutcomes.NeedsConfirmation);
        agents.Calls[0].Request.ConfirmedActionId.ShouldBeNull();
    }

    [Fact]
    public async Task Forged_id_on_confirm_turn_does_not_pass_through()
    {
        var pendingStore = new InMemoryPendingActionStore();
        var sessionId = Guid.NewGuid();
        await pendingStore.SetAsync(
            sessionId,
            new PendingAction("tickets", "real-id", "draft", DateTimeOffset.UtcNow),
            TimeSpan.FromMinutes(10));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([new AgentResponse("done", "ok", null, null, null)])
        });
        var llm = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"yes","confirmed_action_id":"forged"}"""),
            Text("ok"));

        await CreateLoop(llm, agents, new InMemorySessionStore(), pendingStore, new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    "yes",
                    sessionId,
                    "en",
                    false));

        // Policy strips forged id; injects real pending id for matching agent on confirm turn.
        agents.Calls[0].Request.ConfirmedActionId.ShouldBe("real-id");
    }

    [Fact]
    public async Task Wrong_agent_on_confirm_turn_does_not_get_action_id()
    {
        var pendingStore = new InMemoryPendingActionStore();
        var sessionId = Guid.NewGuid();
        await pendingStore.SetAsync(
            sessionId,
            new PendingAction("tickets", "a1", "draft", DateTimeOffset.UtcNow),
            TimeSpan.FromMinutes(10));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "policy text", ["P"], null, null)])
        });
        var llm = new ScriptedRouterLlm(
            ToolCall("knowledge", """{"request":"yes","confirmed_action_id":"a1"}"""),
            Text("policy text"));

        await CreateLoop(llm, agents, new InMemorySessionStore(), pendingStore, new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    "yes",
                    sessionId,
                    "en",
                    false));

        agents.Calls[0].Request.ConfirmedActionId.ShouldBeNull();
    }

    [Fact]
    public async Task Expired_pending_action_blocks_confirmation()
    {
        var pendingStore = new InMemoryPendingActionStore();
        var sessionId = Guid.NewGuid();
        await pendingStore.SetAsync(
            sessionId,
            new PendingAction("tickets", "a1", "draft", DateTimeOffset.UtcNow),
            TimeSpan.FromMilliseconds(40));

        await Task.Delay(80);
        (await pendingStore.GetAsync(sessionId)).ShouldBeNull();

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("needs_confirmation", "Confirm again?", null, "a2", "new draft")
            ])
        });
        var llm = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"yes","confirmed_action_id":"a1"}"""));

        var result = await CreateLoop(llm, agents, new InMemorySessionStore(), pendingStore, new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    "yes",
                    sessionId,
                    "en",
                    false));

        agents.Calls[0].Request.ConfirmedActionId.ShouldBeNull();
        // Without a live pending action, "yes" is still a confirmation word but no id is injected.
        result.IsConfirmation.ShouldBeTrue();
    }

    [Fact]
    public async Task Stale_confirm_button_is_not_treated_as_confirmation()
    {
        var pendingStore = new InMemoryPendingActionStore();
        var sessionId = Guid.NewGuid();
        await pendingStore.SetAsync(
            sessionId,
            new PendingAction("tickets", "current", "draft", DateTimeOffset.UtcNow),
            TimeSpan.FromMinutes(10));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("needs_confirmation", "Confirm?", null, "new", "draft2")
            ])
        });
        var llm = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"confirm old","confirmed_action_id":"stale"}"""));

        var result = await CreateLoop(llm, agents, new InMemorySessionStore(), pendingStore, new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    """{"confirm_action_id":"stale"}""",
                    sessionId,
                    "en",
                    false));

        result.IsConfirmation.ShouldBeFalse();
        agents.Calls[0].Request.ConfirmedActionId.ShouldBeNull();
    }

    [Fact]
    public async Task Pending_store_ttl_expires()
    {
        var store = new InMemoryPendingActionStore();
        var sessionId = Guid.NewGuid();
        await store.SetAsync(
            sessionId,
            new PendingAction("tickets", "a1", "d", DateTimeOffset.UtcNow),
            TimeSpan.FromMilliseconds(30));

        (await store.GetAsync(sessionId)).ShouldNotBeNull();
        await Task.Delay(50);
        (await store.GetAsync(sessionId)).ShouldBeNull();
    }

    private static RouterLlmResult ToolCall(string name, string args) =>
        new(null, [new RouterToolCall("c1", name, args)], 5, 2);

    private static RouterLlmResult Text(string text) =>
        new(text, [], 5, 3);

    private static RoutingLoop CreateLoop(
        IRouterLlm llm,
        IAgentInvoker agents,
        ISessionStore? sessions = null,
        IPendingActionStore? pending = null,
        IQuotaStore? quotas = null) =>
        new(
            llm,
            agents,
            sessions ?? new InMemorySessionStore(),
            pending ?? new InMemoryPendingActionStore(),
            quotas ?? new InMemoryQuotaStore(),
            new InMemoryInFlightLock(),
            new MaskingService([]));

    private static RoutingRequest CreateRequest(string message) =>
        new(new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"), message, null, "en", false);

    private static RoutingConfig CreateConfig() => new()
    {
        Orchestrator = new OrchestratorOptions
        {
            Assistant = new AssistantOptions
            {
                Name = "Employee Assistant",
                Description = "Helps",
                OutOfScopeReply = "Out of scope",
                SystemPromptFile = "prompts/orchestrator_system.md"
            },
            Models =
            {
                ["router"] = new ModelEndpointOptions
                {
                    BaseUrl = "http://localhost:8000/v1",
                    Model = "test"
                }
            },
            Routing = new RoutingOptions
            {
                Model = "router",
                MaxToolHops = 4,
                MaxHistoryTurns = 10,
                MaxContextTokens = 12000,
                MaxToolOutputChars = 4000
            },
            Confirmation = new ConfirmationOptions
            {
                ConfirmWords = ["yes", "confirm", "نعم"],
                PendingActionTtlMinutes = 10
            },
            Limits = new LimitsOptions
            {
                MaxMessageChars = 2000,
                OneRequestInFlightPerEmployee = true,
                RequestTimeoutS = 90
            },
            Auth = new AuthOptions
            {
                Issuer = "https://login.example/v2.0",
                Audience = "api://orch",
                JwksFile = "config/jwks.json"
            },
            Logging = new LoggingOptions(),
            Resilience = new ResilienceOptions()
        },
        Agents = new AgentsOptions
        {
            Agents =
            [
                new AgentOptions
                {
                    Name = "knowledge",
                    DisplayName = "Knowledge",
                    Description = "Policies",
                    Endpoint = "http://localhost/knowledge",
                    Auth = "none",
                    AllowedRoles = ["*"],
                    MaxCallsPerRequest = 2
                },
                new AgentOptions
                {
                    Name = "tickets",
                    DisplayName = "Tickets",
                    Description = "Tickets",
                    Endpoint = "http://localhost/tickets",
                    Auth = "none",
                    Writes = true,
                    Retries = 0,
                    AllowedRoles = ["*"],
                    MaxCallsPerRequest = 2
                }
            ]
        },
        Quotas = new QuotasOptions
        {
            Timezone = "Asia/Riyadh",
            DefaultDailyRequests = 50,
            CountConfirmations = false,
            MessageWhenExceeded = "limit {limit}"
        },
        SystemPromptTemplate = "You are {{assistant_name}}.",
        ConfigVersion = 1,
        PromptVersion = 1
    };
}
