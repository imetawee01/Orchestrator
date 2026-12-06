using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Orchestrator.Api.Auth;
using Orchestrator.Core.Auth;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Eval;
using Orchestrator.Infrastructure.Llm;

namespace Orchestrator.Api.Endpoints;

public static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/admin")
            .RequireAuthorization()
            .RequireRateLimiting(AdminAuth.RateLimitPolicy)
            .AddEndpointFilter(FeatureAccess.Filter);

        group.MapGet("/config", GetConfig).RequiresFeature(OrchestratorFeatures.Model);
        group.MapPost("/reload", Reload).RequiresFeature(OrchestratorFeatures.Model, OrchestratorFeatures.Agents);

        group.MapGet("/orchestrator", GetOrchestrator).RequiresFeature(OrchestratorFeatures.Model);
        group.MapPut("/orchestrator", PutOrchestrator).RequiresFeature(OrchestratorFeatures.Model);
        group.MapGet("/models/available", ListAvailableModels).RequiresFeature(OrchestratorFeatures.Model);

        group.MapGet("/quotas", GetQuotas).RequiresFeature(OrchestratorFeatures.Quotas);
        group.MapPut("/quotas", PutQuotas).RequiresFeature(OrchestratorFeatures.Quotas);

        group.MapGet("/prompt", GetPrompt).RequiresFeature(OrchestratorFeatures.Prompt);
        group.MapPut("/prompt", PutPrompt).RequiresFeature(OrchestratorFeatures.Prompt);

        var agents = group.MapGroup("").RequiresFeature(OrchestratorFeatures.Agents);
        agents.MapGet("/agents", GetAgents);
        agents.MapPut("/agents", PutAgents);
        agents.MapPost("/agents/from-curl", FromCurl);
        agents.MapGet("/agents/{name}", GetAgent);
        agents.MapPut("/agents/{name}", PutAgent);
        agents.MapDelete("/agents/{name}", DeleteAgent);
        agents.MapPost("/agents/{name}/test", TestAgent);

        group.MapGet("/config/versions", GetVersions).RequiresFeature(OrchestratorFeatures.Model);
        group.MapPost("/config/rollback/{version:int}", Rollback).RequiresFeature(OrchestratorFeatures.Model);

        group.MapPost("/routing-eval", RunRoutingEval).RequiresFeature(OrchestratorFeatures.Model);

        group.MapGroup("").RequiresFeature(OrchestratorFeatures.ApiKeys).MapApiKeyAdminRoutes();
        group.MapGroup("").RequiresFeature(OrchestratorFeatures.Access).MapAccessAdminRoutes();

        return group;
    }

    private static IResult GetConfig(IConfigAdminService admin) =>
        Results.Ok(admin.GetEffectiveConfigRedacted());

    private static IResult Reload(IConfigSnapshotProvider config)
    {
        var result = config.Reload();
        return result.Succeeded
            ? Results.Ok(new { succeeded = true, configVersion = result.Snapshot.ConfigVersion, promptVersion = result.Snapshot.PromptVersion })
            : Results.BadRequest(new { succeeded = false, errors = result.Errors });
    }

    private static IResult GetOrchestrator(IConfigAdminService admin) =>
        Results.Ok(admin.GetOrchestratorRedacted());

    private static async Task<IResult> ListAvailableModels(
        IRouterModelCatalog catalog,
        string? baseUrl,
        string? apiKey,
        CancellationToken cancellationToken)
    {
        try
        {
            var models = await catalog.ListInstalledAsync(baseUrl, apiKey, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(new { models, count = models.Count });
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { error = ex.Message, models = Array.Empty<string>() });
        }
    }

    private static IResult PutOrchestrator(OrchestratorOptions body, HttpContext http, IConfigAdminService admin)
    {
        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        var result = admin.PutOrchestrator(body, who);
        return ToWriteResult(result);
    }

    private static IResult GetQuotas(IConfigSnapshotProvider config) =>
        Results.Ok(config.Current.Quotas);

    private static IResult PutQuotas(QuotasOptions body, HttpContext http, IConfigAdminService admin)
    {
        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        return ToWriteResult(admin.PutQuotas(body, who));
    }

    private static IResult GetPrompt(IConfigSnapshotProvider config) =>
        Results.Ok(new { prompt = config.Current.SystemPromptTemplate, prompt_version = config.Current.PromptVersion });

    private static async Task<IResult> PutPrompt(HttpContext http, IConfigAdminService admin)
    {
        using var reader = new StreamReader(http.Request.Body);
        var markdown = await reader.ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(markdown))
            return Results.BadRequest(new { errors = new[] { "Prompt body is required." } });

        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        return ToWriteResult(admin.PutPrompt(markdown, who));
    }

    private static IResult GetAgents(IConfigSnapshotProvider config) =>
        Results.Ok(config.Current.Agents.Agents);

    private static IResult PutAgents(AgentsOptions body, HttpContext http, IConfigAdminService admin)
    {
        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        return ToWriteResult(admin.PutAgents(body, who));
    }

    private static IResult GetAgent(string name, IConfigSnapshotProvider config)
    {
        var agent = config.Current.Agents.Agents
            .FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        return agent is null ? Results.NotFound(new { error = $"Agent '{name}' not found." }) : Results.Ok(agent);
    }

    private static IResult PutAgent(string name, AgentOptions body, HttpContext http, IConfigAdminService admin)
    {
        if (!string.Equals(name, body.Name, StringComparison.OrdinalIgnoreCase))
            body.Name = name;

        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        return ToWriteResult(admin.PutAgent(body, who));
    }

    private static IResult DeleteAgent(string name, HttpContext http, IConfigAdminService admin)
    {
        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        return ToWriteResult(admin.DeleteAgent(name, who));
    }

    private static IResult FromCurl(FromCurlRequest body, HttpContext http, IConfigAdminService admin)
    {
        var parsed = CurlToAgentParser.Parse(body.Curl ?? string.Empty, body.Name);
        if (!parsed.Succeeded || parsed.Agent is null)
            return Results.BadRequest(new { succeeded = false, errors = parsed.Errors });

        if (body.Save != true)
        {
            return Results.Ok(new
            {
                succeeded = true,
                saved = false,
                agent = parsed.Agent,
                notes = parsed.Notes
            });
        }

        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        var write = admin.PutAgent(parsed.Agent, who);
        if (!write.Succeeded)
            return Results.BadRequest(new { succeeded = false, errors = write.Errors, notes = parsed.Notes });

        return Results.Ok(new
        {
            succeeded = true,
            saved = true,
            agent = parsed.Agent,
            notes = parsed.Notes,
            config_version = write.Snapshot.ConfigVersion
        });
    }

    private sealed record FromCurlRequest(string? Curl, string? Name, bool? Save);

    private static async Task<IResult> TestAgent(
        string name,
        IConfigSnapshotProvider config,
        IAgentInvoker agents,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var agent = config.Current.Agents.Agents
            .FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (agent is null)
            return Results.NotFound(new { error = $"Agent '{name}' not found." });

        var employee = http.User.ToEmployeePrincipal(http);
        var employeeId = employee?.EmployeeId ?? "connectivity-test@orchestrator.local";
        var request = new AgentRequest(
            "Admin connectivity test",
            null,
            Guid.NewGuid().ToString("D"),
            Guid.NewGuid().ToString("D"),
            "en",
            null,
            employeeId.Contains('@', StringComparison.Ordinal) ? employeeId : "connectivity-test@orchestrator.local",
            employee?.DisplayName ?? "Connectivity test",
            employeeId);

        var response = await agents.InvokeAsync(agent, request, employee?.RawAccessToken, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(new
        {
            agent = agent.Name,
            endpoint = agent.Endpoint,
            response
        });
    }

    private static IResult GetVersions(IConfigAdminService admin, string? file = null) =>
        Results.Ok(admin.GetVersions(file));

    private static IResult Rollback(int version, HttpContext http, IConfigAdminService admin)
    {
        var who = http.User.ToEmployeePrincipal(http)?.EmployeeId ?? "unknown";
        return ToWriteResult(admin.Rollback(version, who));
    }

    private static async Task<IResult> RunRoutingEval(IRoutingEvalRunner eval, CancellationToken cancellationToken)
    {
        var report = await eval.RunAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(report);
    }

    private static IResult ToWriteResult(ConfigWriteResult result) =>
        result.Succeeded
            ? Results.Ok(new
            {
                succeeded = true,
                config_version = result.Snapshot.ConfigVersion,
                prompt_version = result.Snapshot.PromptVersion
            })
            : Results.BadRequest(new { succeeded = false, errors = result.Errors });
}
