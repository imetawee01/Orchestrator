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

public sealed class RoutingLoopTests
{
    [Fact]
    public async Task Single_agent_returns_agent_answer_verbatim()
    {
        var llm = new ScriptedRouterLlm(
            ToolCall("knowledge", """{"request":"remote work policy"}"""),
            Text("LLM must not rewrite this."));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "Remote work is allowed 3 days/week.", ["Policy v1"], null, null)
            ])
        });

        var loop = CreateLoop(llm, agents);
        var result = await loop.RunAsync(CreateConfig(), CreateRequest("What is the remote work policy?"));

        result.Outcome.ShouldBe(TurnOutcomes.Answered);
        result.Answer.ShouldBe("Remote work is allowed 3 days/week.");
        result.Sources.ShouldContain("Policy v1");
        result.Hops.ShouldBe(1);
        agents.Calls.Count.ShouldBe(1);
        // Clear policy/document intent is routed without waiting on the local LLM.
        llm.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task Intent_fallback_routes_ticket_request_when_llm_skips_tools()
    {
        var llm = new ScriptedRouterLlm(Text("I will help you raise a ticket myself."));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("done", "Pick a category from the catalog.", null, null, null)
            ])
        });

        var result = await CreateLoop(llm, agents)
            .RunAsync(CreateConfig(), CreateRequest("I NEED TO RAISE A TICKET"));

        result.Outcome.ShouldBe(TurnOutcomes.Answered);
        result.Answer.ShouldBe("Pick a category from the catalog.");
        agents.Calls.Select(c => c.Agent).ShouldBe(["tickets"]);
        llm.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task Sticky_agent_skips_llm_on_wizard_follow_up()
    {
        var sessions = new InMemorySessionStore();
        await sessions.SaveAsync(
            new ConversationSession(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                "emp-1",
                [new ChatTurn("user", "raise ticket", DateTimeOffset.UtcNow)],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "tickets"),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("should not be used"));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("done", "Service items under IT Support.", null, null, null)
            ])
        });

        var result = await CreateLoop(llm, agents, sessions, new InMemoryPendingActionStore(), new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    "1",
                    Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    "en",
                    false));

        result.Answer.ShouldBe("Service items under IT Support.");
        agents.Calls.Count.ShouldBe(1);
        llm.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task Document_question_routes_to_knowledge_even_if_tickets_was_sticky()
    {
        var sessions = new InMemorySessionStore();
        await sessions.SaveAsync(
            new ConversationSession(
                Guid.Parse("22222222-2222-2222-2222-222222222222"),
                "emp-1",
                [new ChatTurn("user", "raise ticket", DateTimeOffset.UtcNow)],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "tickets"),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("should not invent an answer"));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "Remote work is allowed 3 days/week.", ["Policy"], null, null)
            ]),
            ["tickets"] = new([
                new AgentResponse("done", "should not run", null, null, null)
            ])
        });

        var result = await CreateLoop(llm, agents, sessions, new InMemoryPendingActionStore(), new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    "What is the remote work policy document?",
                    Guid.Parse("22222222-2222-2222-2222-222222222222"),
                    "en",
                    false));

        result.Answer.ShouldBe("Remote work is allowed 3 days/week.");
        agents.Calls.Select(c => c.Agent).ShouldBe(["knowledge"]);
        llm.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task Knowledge_follow_up_stays_on_knowledge()
    {
        var sessions = new InMemorySessionStore();
        await sessions.SaveAsync(
            new ConversationSession(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                "emp-1",
                [new ChatTurn("user", "ما تعريف التصور", DateTimeOffset.UtcNow)],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "knowledge"),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("should not invent"));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "التصور غير التصديق.", null, null, null)
            ])
        });

        var result = await CreateLoop(llm, agents, sessions, new InMemoryPendingActionStore(), new InMemoryQuotaStore())
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "token"),
                    "الفرق بين التصور والتصديق",
                    Guid.Parse("33333333-3333-3333-3333-333333333333"),
                    "ar",
                    false));

        result.Answer.ShouldBe("التصور غير التصديق.");
        agents.Calls.Select(c => c.Agent).ShouldBe(["knowledge"]);
        llm.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task First_agent_done_stops_without_chaining_or_llm_rewrite()
    {
        var llm = new ScriptedRouterLlm(
            ToolCall("knowledge", """{"request":"laptop policy"}"""),
            ToolCall("tickets", """{"request":"create ticket for broken laptop"}"""),
            Text("Policy checked and a ticket draft is ready."));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "Hardware replacement is covered.", ["HW Policy"], null, null)
            ]),
            ["tickets"] = new([
                new AgentResponse("done", "Ticket T-1 created.", null, null, null)
            ])
        });

        var result = await CreateLoop(llm, agents)
            .RunAsync(CreateConfig(), CreateRequest("Laptop broken — what is the policy and open a ticket"));

        result.Outcome.ShouldBe(TurnOutcomes.Answered);
        // Clear ticket signal wins a mixed ask; answer is still verbatim from that agent.
        result.Answer.ShouldBe("Ticket T-1 created.");
        agents.Calls.Select(c => c.Agent).ShouldBe(["tickets"]);
        llm.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task Needs_info_stops_loop()
    {
        var llm = new ScriptedRouterLlm(
            ToolCall("tickets", """{"request":"my laptop"}"""));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["tickets"] = new([
                new AgentResponse("needs_info", "Which building are you in?", null, null, null)
            ])
        });

        var result = await CreateLoop(llm, agents)
            .RunAsync(CreateConfig(), CreateRequest("My laptop won't turn on"));

        result.Outcome.ShouldBe(TurnOutcomes.NeedsInfo);
        result.Answer.ShouldContain("building");
    }

    [Fact]
    public async Task Hop_limit_returns_fallback()
    {
        // Unknown tools keep the loop going until the hop limit (done answers stop immediately).
        var llm = new ScriptedRouterLlm(
            ToolCall("missing", """{"request":"a"}"""),
            ToolCall("missing", """{"request":"b"}"""),
            ToolCall("missing", """{"request":"c"}"""));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>());

        var config = CreateConfig();
        config.Orchestrator.Routing.MaxToolHops = 2;

        var result = await CreateLoop(llm, agents).RunAsync(config, CreateRequest("loop forever"));
        result.Outcome.ShouldBe(TurnOutcomes.HopLimit);
    }

    [Fact]
    public async Task Role_without_access_does_not_call_restricted_agent()
    {
        var llm = new ScriptedRouterLlm(
            ToolCall("hr", """{"request":"leave balance"}"""),
            Text("I can help with policies and tickets."));

        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["hr"] = new([new AgentResponse("done", "should not run", null, null, null)])
        });

        var config = CreateConfig();
        config.Agents.Agents.Add(new AgentOptions
        {
            Name = "hr",
            DisplayName = "HR",
            Description = "HR",
            Endpoint = "http://localhost/hr",
            Auth = "none",
            Enabled = true,
            AllowedRoles = ["manager"],
            Writes = true,
            Retries = 0
        });

        var employee = new EmployeePrincipal("emp-1", "Sara", ["employee"], "token");
        var result = await CreateLoop(llm, agents)
            .RunAsync(config, new RoutingRequest(employee, "leave balance now", null, "en", false));

        agents.Calls.Count.ShouldBe(0);
        // Restricted HR tool is skipped; with tickets+knowledge available we ask intent instead of guessing.
        result.Outcome.ShouldBe(TurnOutcomes.NeedsInfo);
        result.Answer.ShouldContain("support ticket");
    }

    [Fact]
    public async Task Agent_timeout_returns_agent_error_verbatim()
    {
        var llm = new ScriptedRouterLlm(
            ToolCall("knowledge", """{"request":"x"}"""),
            Text("LLM rewrite must not appear."));

        var agents = new TimingOutAgentInvoker();
        // Vague message so intent does not short-circuit; LLM chooses the tool.
        var result = await CreateLoop(llm, agents)
            .RunAsync(CreateConfig(), CreateRequest("please look into this for me"));

        result.Outcome.ShouldBe(TurnOutcomes.Error);
        result.Answer.ShouldBe("The agent timed out.");
        llm.CallCount.ShouldBe(1);
    }

    private static RouterLlmResult ToolCall(string name, string args) =>
        new(null, [new RouterToolCall("c1", name, args)], 5, 2);

    private static RouterLlmResult Text(string text) =>
        new(text, [], 5, 3);

    private static RoutingLoop CreateLoop(IRouterLlm llm, IAgentInvoker agents) =>
        CreateLoop(llm, agents, new InMemorySessionStore(), new InMemoryPendingActionStore(), new InMemoryQuotaStore());

    private static RoutingLoop CreateLoop(
        IRouterLlm llm,
        IAgentInvoker agents,
        ISessionStore sessions,
        IPendingActionStore pending,
        IQuotaStore quotas) =>
        new(
            llm,
            agents,
            sessions,
            pending,
            quotas,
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
            Confirmation = new ConfirmationOptions { ConfirmWords = ["yes", "نعم"] },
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
            MessageWhenExceeded = "limit {limit}"
        },
        SystemPromptTemplate = "You are {{assistant_name}}.",
        ConfigVersion = 1,
        PromptVersion = 1
    };

    private sealed class TimingOutAgentInvoker : IAgentInvoker
    {
        public Task<AgentResponse> InvokeAsync(
            AgentOptions agent,
            AgentRequest request,
            string? userAccessToken,
            CancellationToken cancellationToken = default) =>
            throw new TaskCanceledException("timeout");
    }
}
