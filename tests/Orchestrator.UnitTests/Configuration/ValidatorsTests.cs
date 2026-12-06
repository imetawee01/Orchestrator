using Orchestrator.Core.Configuration;
using Orchestrator.Core.Configuration.Validators;
using Shouldly;

namespace Orchestrator.UnitTests.Configuration;

public sealed class ValidatorsTests
{
    [Fact]
    public void Orchestrator_valid_default_shape_passes()
    {
        var options = CreateValidOrchestrator();
        var result = new OrchestratorOptionsValidator().Validate(null, options);
        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Orchestrator_rejects_unknown_routing_model()
    {
        var options = CreateValidOrchestrator();
        options.Routing.Model = "missing";
        var result = new OrchestratorOptionsValidator().Validate(null, options);
        result.Failed.ShouldBeTrue();
        result.Failures!.ShouldContain(f => f.Contains("routing.model", StringComparison.Ordinal));
    }

    [Fact]
    public void Orchestrator_rejects_missing_jwks()
    {
        var options = CreateValidOrchestrator();
        options.Auth.JwksFile = null;
        options.Auth.JwksUrl = null;
        var result = new OrchestratorOptionsValidator().Validate(null, options);
        result.Failed.ShouldBeTrue();
        result.Failures!.ShouldContain(f => f.Contains("jwks", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Orchestrator_rejects_invalid_mask_regex()
    {
        var options = CreateValidOrchestrator();
        options.Logging.MaskPatterns =
        [
            new MaskPatternOptions { Name = "bad", Regex = "[", ReplaceWith = "x" }
        ];
        var result = new OrchestratorOptionsValidator().Validate(null, options);
        result.Failed.ShouldBeTrue();
    }

    [Fact]
    public void Agents_rejects_invalid_name_and_duplicate()
    {
        var options = new AgentsOptions
        {
            Agents =
            [
                CreateValidAgent("knowledge"),
                CreateValidAgent("Bad-Name"),
                CreateValidAgent("knowledge")
            ]
        };

        var result = new AgentsOptionsValidator().Validate(null, options);
        result.Failed.ShouldBeTrue();
        result.Failures!.Count().ShouldBeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void Agents_rejects_retries_on_writes()
    {
        var agent = CreateValidAgent("tickets");
        agent.Writes = true;
        agent.Retries = 2;
        var result = new AgentsOptionsValidator().Validate(null, new AgentsOptions { Agents = [agent] });
        result.Failed.ShouldBeTrue();
        result.Failures!.ShouldContain(f => f.Contains("retries", StringComparison.Ordinal));
    }

    [Fact]
    public void Agents_requires_api_key_when_auth_is_api_key()
    {
        var agent = CreateValidAgent("ext");
        agent.Auth = AgentAuthModes.ApiKey;
        agent.ApiKey = null;
        var result = new AgentsOptionsValidator().Validate(null, new AgentsOptions { Agents = [agent] });
        result.Failed.ShouldBeTrue();
    }

    [Fact]
    public void Quotas_accepts_Asia_Riyadh()
    {
        var options = new QuotasOptions
        {
            Timezone = "Asia/Riyadh",
            DefaultDailyRequests = 5,
            MessageWhenExceeded = "limit {limit}"
        };
        new QuotasOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Quotas_rejects_unknown_timezone()
    {
        var options = new QuotasOptions
        {
            Timezone = "Not/AZone",
            MessageWhenExceeded = "x"
        };
        new QuotasOptionsValidator().Validate(null, options).Failed.ShouldBeTrue();
    }

    private static OrchestratorOptions CreateValidOrchestrator() => new()
    {
        Assistant = new AssistantOptions
        {
            Name = "Employee Assistant",
            Description = "Helps employees",
            DefaultLanguage = "auto",
            SystemPromptFile = "prompts/orchestrator_system.md",
            OutOfScopeReply = "Out of scope"
        },
        Models =
        {
            ["router"] = new ModelEndpointOptions
            {
                BaseUrl = "http://localhost:8000/v1",
                Model = "test-model",
                Temperature = 0,
                MaxTokens = 800,
                TimeoutS = 60
            }
        },
        Routing = new RoutingOptions { Model = "router" },
        Confirmation = new ConfirmationOptions
        {
            ConfirmWords = ["yes", "نعم"],
            PendingActionTtlMinutes = 10
        },
        Limits = new LimitsOptions(),
        Auth = new AuthOptions
        {
            Issuer = "https://login.example/v2.0",
            Audience = "api://orch",
            JwksFile = "config/jwks.json"
        },
        Logging = new LoggingOptions
        {
            MaskPatterns =
            [
                new MaskPatternOptions
                {
                    Name = "saudi_national_id",
                    Regex = @"\b[12]\d{9}\b",
                    ReplaceWith = "[ID]"
                }
            ]
        },
        Resilience = new ResilienceOptions()
    };

    private static AgentOptions CreateValidAgent(string name) => new()
    {
        Name = name,
        DisplayName = name,
        Description = "desc",
        Endpoint = "http://localhost:9000/agent",
        Auth = AgentAuthModes.None,
        AllowedRoles = ["*"],
        TimeoutS = 30,
        Retries = 0,
        MaxCallsPerRequest = 2
    };
}
