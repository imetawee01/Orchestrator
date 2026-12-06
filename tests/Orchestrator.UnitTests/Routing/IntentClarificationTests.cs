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

public sealed class IntentClarificationTests
{
    [Fact]
    public async Task Ambiguous_or_unclear_intent_asks_ticket_vs_knowledge()
    {
        var sessions = new InMemorySessionStore();
        await sessions.SaveAsync(
            new ConversationSession(
                Guid.Parse("44444444-4444-4444-4444-444444444444"),
                "emp-1",
                [],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "tickets"),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("should not invent"));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "docs", null, null, null)]),
            ["tickets"] = new([new AgentResponse("done", "ticket", null, null, null)])
        });

        // Mixed: sticky tickets session + knowledge wording + ticket wording.
        var result = await CreateLoop(llm, agents, sessions)
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "t"),
                    "I need the laptop policy document and maybe a ticket",
                    Guid.Parse("44444444-4444-4444-4444-444444444444"),
                    "en",
                    false));

        result.Outcome.ShouldBe(TurnOutcomes.NeedsInfo);
        result.Answer.ShouldContain("support ticket");
        result.Answer.ShouldContain("knowledge base");
        agents.Calls.Count.ShouldBe(0);

        var saved = await sessions.GetAsync("emp-1");
        saved!.PendingIntentMessage.ShouldNotBeNull();
        saved.PendingIntentMessage.ShouldContain("laptop policy");
    }

    [Fact]
    public async Task Clarification_choice_routes_original_message_to_knowledge()
    {
        var sessions = new InMemorySessionStore();
        var sessionId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        await sessions.SaveAsync(
            new ConversationSession(
                sessionId,
                "emp-1",
                [],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "tickets",
                PendingIntentMessage: "ما تعريف التصور"),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("unused"));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse("done", "تعريف التصور من قاعدة المعرفة", null, null, null)
            ]),
            ["tickets"] = new([new AgentResponse("done", "should not run", null, null, null)])
        });

        var result = await CreateLoop(llm, agents, sessions)
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "t"),
                    "2",
                    sessionId,
                    "ar",
                    false));

        result.Outcome.ShouldBe(TurnOutcomes.Answered);
        result.Answer.ShouldBe("تعريف التصور من قاعدة المعرفة");
        agents.Calls.Select(c => c.Agent).ShouldBe(["knowledge"]);
        agents.Calls[0].Request.Request.ShouldBe("ما تعريف التصور");

        var saved = await sessions.GetAsync("emp-1");
        saved!.PendingIntentMessage.ShouldBeNull();
        saved.ActiveAgentName.ShouldBe("knowledge");
    }

    [Fact]
    public async Task Knowledge_follow_up_reuses_rager_sessionId()
    {
        var sessions = new InMemorySessionStore();
        var sessionId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        await sessions.SaveAsync(
            new ConversationSession(
                sessionId,
                "emp-1",
                [new ChatTurn("user", "ما تعريف التصور", DateTimeOffset.UtcNow)],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "knowledge",
                AgentSessionIds: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["knowledge"] = "rager-prev-session"
                }),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("unused"));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([
                new AgentResponse(
                    "done",
                    "المزيد من التفاصيل",
                    ["11-44.pdf#6"],
                    null,
                    null,
                    "rager-next-session")
            ])
        });

        var result = await CreateLoop(llm, agents, sessions)
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "t"),
                    "الفرق بين التصور والتصديق",
                    sessionId,
                    "ar",
                    false));

        result.Outcome.ShouldBe(TurnOutcomes.Answered);
        agents.Calls.Count.ShouldBe(1);
        agents.Calls[0].Request.AgentSessionId.ShouldBe("rager-prev-session");
        result.Sources.ShouldContain("11-44.pdf#6");

        var saved = await sessions.GetAsync("emp-1");
        saved!.AgentSessionIds!["knowledge"].ShouldBe("rager-next-session");
    }

    [Fact]
    public async Task Translate_last_answer_uses_router_not_knowledge()
    {
        var sessions = new InMemorySessionStore();
        var sessionId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        await sessions.SaveAsync(
            new ConversationSession(
                sessionId,
                "emp-1",
                [
                    new ChatTurn("user", "What are end users responsibilities?", DateTimeOffset.UtcNow),
                    new ChatTurn(
                        "assistant",
                        "1. **Data management:** Handle data per protection policies.",
                        DateTimeOffset.UtcNow)
                ],
                DateTimeOffset.UtcNow,
                ActiveAgentName: "knowledge"),
            TimeSpan.FromHours(1));

        var llm = new ScriptedRouterLlm(Text("1. **إدارة البيانات:** تعامل مع البيانات وفق سياسات الحماية."));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "should not call knowledge", null, null, null)])
        });

        var result = await CreateLoop(llm, agents, sessions)
            .RunAsync(
                CreateConfig(),
                new RoutingRequest(
                    new EmployeePrincipal("emp-1", "Sara", ["employee"], "t"),
                    "can you translate the last request into Arabic",
                    sessionId,
                    "en",
                    false));

        result.Outcome.ShouldBe(TurnOutcomes.Answered);
        agents.Calls.Count.ShouldBe(0);
        llm.CallCount.ShouldBe(1);
        llm.SeenMessages[0][0].Content.ShouldContain("Data management");
        llm.SeenMessages[0][0].Content.ShouldNotContain("can you translate");
        result.Answer.ShouldContain("إدارة البيانات");
        result.Answer.ShouldNotContain("ترجمة طلب");
    }

    [Fact]
    public void ParseIntentChoice_accepts_arabic_and_numbers()
    {
        var agents = SampleAgents();
        AgentIntentMatcher.ParseIntentChoice("1", agents)!.Name.ShouldBe("tickets");
        AgentIntentMatcher.ParseIntentChoice("2", agents)!.Name.ShouldBe("knowledge");
        AgentIntentMatcher.ParseIntentChoice("تذكرة", agents)!.Name.ShouldBe("tickets");
        AgentIntentMatcher.ParseIntentChoice("معرفة", agents)!.Name.ShouldBe("knowledge");
    }

    private static RoutingLoop CreateLoop(
        IRouterLlm llm,
        IAgentInvoker agents,
        ISessionStore sessions) =>
        new(
            llm,
            agents,
            sessions,
            new InMemoryPendingActionStore(),
            new InMemoryQuotaStore(),
            new InMemoryInFlightLock(),
            new MaskingService([]));

    private static RouterLlmResult Text(string text) => new(text, [], 1, 1);

    private static List<AgentOptions> SampleAgents() =>
    [
        new()
        {
            Name = "knowledge",
            DisplayName = "Knowledge",
            Description = "docs",
            Endpoint = "http://localhost/k",
            Auth = "none",
            Enabled = true,
            AllowedRoles = ["*"]
        },
        new()
        {
            Name = "tickets",
            DisplayName = "Tickets",
            Description = "tickets",
            Endpoint = "http://localhost/t",
            Auth = "none",
            Enabled = true,
            AllowedRoles = ["*"]
        }
    ];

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
            Timezone = "UTC",
            DefaultDailyRequests = 100,
            MessageWhenExceeded = "limit {limit}"
        },
        SystemPromptTemplate = "You are {{assistant_name}}.",
        ConfigVersion = 1,
        PromptVersion = 1
    };
}
