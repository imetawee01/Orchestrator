using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.IntegrationTests.Support;

namespace Orchestrator.IntegrationTests;

public sealed class ObservabilityEndpointTests
{
    [Fact]
    public async Task Health_live_and_ready_return_ok()
    {
        await using var factory = new OrchestratorFactory(
            new TestAuth(),
            new ScriptedRouterLlm(new RouterLlmResult("ok", [], 1, 1)),
            new ScriptedAgentInvoker(new()));

        var client = factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var body = await ready.Content.ReadAsStringAsync();
        Assert.Contains("Healthy", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Metrics_exposes_prometheus_and_orch_instruments_after_chat()
    {
        var auth = new TestAuth();
        await using var factory = new OrchestratorFactory(
            auth,
            new ScriptedRouterLlm(new RouterLlmResult("Hello from metrics", [], 3, 2)),
            new ScriptedAgentInvoker(new()));

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.CreateToken("emp-m8", "Metrics User", ["employee"]));

        var chat = await client.PostAsJsonAsync("/v1/chat?stream=false", new { message = "hi" });
        Assert.Equal(HttpStatusCode.OK, chat.StatusCode);

        var metrics = await client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        var text = await metrics.Content.ReadAsStringAsync();
        Assert.Contains("orch_requests", text);
        Assert.Contains("orch_request_latency_ms", text);
        Assert.Contains("orch_config_version", text);
    }
}
