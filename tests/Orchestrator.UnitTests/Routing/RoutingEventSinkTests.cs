using System.Threading.Channels;
using Orchestrator.Core.Auth;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Masking;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.Redis;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class RoutingEventSinkTests
{
    [Fact]
    public async Task Publishes_status_and_tokens_when_streaming()
    {
        var channel = Channel.CreateUnbounded<RoutingStreamEvent>();
        var sink = new ChannelRoutingEventSink(channel.Writer);

        var llm = new ScriptedRouterLlm(
            new RouterLlmResult(null, [new RouterToolCall("1", "knowledge", """{"request":"x"}""")], 1, 1),
            new RouterLlmResult("Final answer here", [], 1, 1));
        var agents = new ScriptedAgentInvoker(new Dictionary<string, Queue<AgentResponse>>
        {
            ["knowledge"] = new([new AgentResponse("done", "tool", ["S"], null, null)])
        });

        var loop = new RoutingLoop(
            llm,
            agents,
            new InMemorySessionStore(),
            new InMemoryPendingActionStore(),
            new InMemoryQuotaStore(),
            new InMemoryInFlightLock(),
            new MaskingService([]));

        var run = loop.RunAsync(
            CreateConfig(),
            new RoutingRequest(
                new EmployeePrincipal("emp-1", "Sara", ["employee"], "t"),
                "policy?",
                null,
                "en",
                Stream: true),
            sink);

        _ = Task.Run(async () =>
        {
            try { await run; }
            finally { channel.Writer.TryComplete(); }
        });

        var events = new List<RoutingStreamEvent>();
        await foreach (var evt in channel.Reader.ReadAllAsync())
            events.Add(evt);

        await run;

        events.ShouldContain(e => e.EventType == SseEventTypes.Status);
        events.ShouldContain(e => e.EventType == SseEventTypes.Token);
        events.Count(e => e.EventType == SseEventTypes.Token).ShouldBeGreaterThan(0);
    }

    private static RoutingConfig CreateConfig() => new()
    {
        Orchestrator = new OrchestratorOptions
        {
            Assistant = new AssistantOptions
            {
                Name = "A",
                Description = "D",
                OutOfScopeReply = "no",
                SystemPromptFile = "prompts/orchestrator_system.md"
            },
            Models = { ["router"] = new ModelEndpointOptions { BaseUrl = "http://localhost/v1", Model = "m" } },
            Routing = new RoutingOptions { Model = "router", MaxToolHops = 4, MaxToolOutputChars = 4000 },
            Confirmation = new ConfirmationOptions { ConfirmWords = ["yes"] },
            Limits = new LimitsOptions { MaxMessageChars = 2000, OneRequestInFlightPerEmployee = true, RequestTimeoutS = 30 },
            Auth = new AuthOptions { Issuer = "i", Audience = "a", JwksFile = "config/jwks.json" },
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
                    Description = "d",
                    Endpoint = "http://localhost/a",
                    Auth = "none",
                    AllowedRoles = ["*"],
                    StatusMessage = "Checking docs…"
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
}
