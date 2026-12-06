using System.Net.Http;
using Orchestrator.Core.Configuration;
using Orchestrator.Infrastructure.Agents;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.UnitTests.ConfigStore;

public sealed class CurlToAgentParserTests
{
    [Fact]
    public void Parses_bearer_url_and_suggests_name()
    {
        var curl = """
            curl -X POST 'https://agents.internal/knowledge/agent' \
              -H 'Authorization: Bearer secret-token' \
              -H 'Content-Type: application/json' \
              -d '{"request":"hi"}'
            """;

        var result = CurlToAgentParser.Parse(curl);
        Assert.True(result.Succeeded);
        Assert.NotNull(result.Agent);
        Assert.Equal("https://agents.internal/knowledge/agent", result.Agent!.Endpoint);
        Assert.Equal(AgentAuthModes.ApiKey, result.Agent.Auth);
        Assert.Equal("secret-token", result.Agent.ApiKey);
        Assert.Equal("Authorization", result.Agent.ExtraParameters["api_key_header"]);
        Assert.Equal("Bearer", result.Agent.ExtraParameters["authorization_scheme"]);
        Assert.Equal("knowledge", result.Agent.Name);
    }

    [Fact]
    public void Parses_x_api_key_header()
    {
        var curl = """
            curl https://api.example.com/tickets/agent -H "X-Api-Key: abc123"
            """;

        var result = CurlToAgentParser.Parse(curl, preferredName: "tickets");
        Assert.True(result.Succeeded);
        Assert.Equal("tickets", result.Agent!.Name);
        Assert.Equal("abc123", result.Agent.ApiKey);
        Assert.Equal("X-Api-Key", result.Agent.ExtraParameters["api_key_header"]);
    }

    [Fact]
    public void BuildRequestJson_includes_message_alias()
    {
        var agent = new AgentOptions { Name = "t", DisplayName = "T", Description = "d", Endpoint = "http://localhost/a" };
        var json = Orchestrator.Infrastructure.Agents.AgentClient.BuildRequestJson(
            agent,
            new Orchestrator.Core.Contracts.AgentRequest("hello", null, "s", "t", "en"));
        Assert.Contains("\"message\":\"hello\"", json);
        Assert.Contains("\"request\":\"hello\"", json);
    }

    [Fact]
    public void BuildRequestJson_rager_style_sends_question_and_sessionId_only()
    {
        var agent = new AgentOptions
        {
            Name = "knowledge",
            DisplayName = "Knowledge",
            Description = "d",
            Endpoint = "http://localhost:5080/v1/exposures/allapis/ask",
            ExtraParameters =
            {
                ["request_style"] = "rager"
            }
        };

        var json = Orchestrator.Infrastructure.Agents.AgentClient.BuildRequestJson(
            agent,
            new Orchestrator.Core.Contracts.AgentRequest(
                "What is conception?",
                null,
                "orch-session",
                "turn",
                "en",
                "rager-session-1"));

        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("What is conception?", root.GetProperty("question").GetString());
        Assert.Equal("rager-session-1", root.GetProperty("sessionId").GetString());
        Assert.False(root.TryGetProperty("session_id", out _));
        Assert.False(root.TryGetProperty("message", out _));
        Assert.False(root.TryGetProperty("category", out _));
        Assert.Equal(2, root.EnumerateObject().Count());
    }

    [Fact]
    public void BuildRequestJson_rager_style_includes_email()
    {
        var agent = new AgentOptions
        {
            Name = "knowledge",
            DisplayName = "Knowledge",
            Description = "d",
            Endpoint = "http://localhost:5080/v1/exposures/knowledge-api/ask",
            ExtraParameters = { ["request_style"] = "rager" }
        };

        var json = AgentClient.BuildRequestJson(
            agent,
            new Orchestrator.Core.Contracts.AgentRequest(
                "policy?", null, "s", "t", "en", null,
                "user@company.com", "User Name", "user@company.com"));

        Assert.Contains("\"email\":\"user@company.com\"", json);
    }

    [Fact]
    public void BuildRequestJson_thiqah_chat_includes_user_block()
    {
        var agent = new AgentOptions
        {
            Name = "tickets",
            DisplayName = "Tickets",
            Description = "d",
            Endpoint = "http://localhost:5135/api/v1/agent/chat",
            ExtraParameters = { ["request_style"] = "thiqah_chat" }
        };

        var json = AgentClient.BuildRequestJson(
            agent,
            new Orchestrator.Core.Contracts.AgentRequest(
                "list services", null, "orch", "turn", "en", "conv-1",
                "employee@thiqah.sa", "Employee Name", "emp-1042"));

        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("list services", root.GetProperty("message").GetString());
        Assert.Equal("conv-1", root.GetProperty("conversationId").GetString());
        var user = root.GetProperty("user");
        Assert.Equal("employee@thiqah.sa", user.GetProperty("email").GetString());
        Assert.Equal("Employee Name", user.GetProperty("name").GetString());
        Assert.Equal("emp-1042", user.GetProperty("externalId").GetString());
        Assert.False(root.TryGetProperty("request", out _));
    }

    [Fact]
    public void ApplyConsumerEmailHeader_sets_X_Consumer_Email_for_rager()
    {
        var agent = new AgentOptions
        {
            Name = "knowledge",
            DisplayName = "K",
            Description = "d",
            Endpoint = "http://localhost/a",
            ExtraParameters = { ["request_style"] = "rager" }
        };
        var request = new Orchestrator.Core.Contracts.AgentRequest(
            "q", null, "s", "t", "en", null, "a@b.com", "A", "a@b.com");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, agent.Endpoint);

        AgentClient.ApplyConsumerEmailHeader(httpRequest, agent, request);

        Assert.True(httpRequest.Headers.TryGetValues(AgentClient.ConsumerEmailHeader, out var values));
        Assert.Equal("a@b.com", values!.Single());
    }

    [Fact]
    public void BuildRequestJson_rager_style_includes_configured_category()
    {
        var agent = new AgentOptions
        {
            Name = "knowledge",
            DisplayName = "Knowledge",
            Description = "d",
            Endpoint = "http://localhost/a",
            ExtraParameters =
            {
                ["request_style"] = "rager",
                ["category"] = "philosophy"
            }
        };

        var json = Orchestrator.Infrastructure.Agents.AgentClient.BuildRequestJson(
            agent,
            new Orchestrator.Core.Contracts.AgentRequest("q", null, "s", "t", "en"));

        Assert.Contains("\"question\":\"q\"", json);
        Assert.Contains("\"category\":\"philosophy\"", json);
    }

    [Fact]
    public void Fails_without_url()
    {
        var result = CurlToAgentParser.Parse("curl -H 'Authorization: Bearer x'");
        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
    }
}
