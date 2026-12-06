using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Orchestrator.Api.Auth;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Feedback;
using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.Agents;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Feedback;

namespace Orchestrator.Api.Endpoints;

public static class FeedbackEndpoints
{
    public static RouteGroupBuilder MapFeedbackEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1").RequireAuthorization()
            .AddEndpointFilter(FeatureAccess.Filter)
            .RequiresFeature(Orchestrator.Core.Auth.OrchestratorFeatures.Chat);
        group.MapPost("/feedback", PostFeedbackAsync);
        return group;
    }

    private static async Task<IResult> PostFeedbackAsync(
        HttpContext httpContext,
        FeedbackRequestBody body,
        IFeedbackStore feedbackStore,
        IFeedbackDatasetWriter datasetWriter,
        IEmployeeKeyHasher employeeKeyHasher,
        IConfigSnapshotProvider config,
        IHttpClientFactory httpClientFactory,
        ITurnOwnershipStore turnOwnership,
        CancellationToken cancellationToken)
    {
        var employee = httpContext.User.ToEmployeePrincipal(httpContext);
        if (employee is null)
            return Results.Unauthorized();

        if (body.TurnId == Guid.Empty)
            return Results.BadRequest(new { code = "invalid_request", message = "turn_id is required." });

        if (body.Rating is not null and not (1 or -1))
            return Results.BadRequest(new { code = "invalid_request", message = "rating must be 1, -1, or null." });

        if (!string.IsNullOrEmpty(body.Comment) && body.Comment.Length > 2000)
            return Results.BadRequest(new { code = "invalid_request", message = "comment is too long." });

        if (!turnOwnership.BelongsTo(body.TurnId, employee.EmployeeId))
            return Results.NotFound(new { code = "turn_not_found", message = "Turn was not found for this employee." });

        var entry = new FeedbackEntry(
            Guid.NewGuid(),
            body.TurnId,
            employee.EmployeeId,
            body.Rating,
            body.Comment,
            body.CorrectedAnswer,
            DateTimeOffset.UtcNow);

        await feedbackStore.SaveAsync(entry, cancellationToken).ConfigureAwait(false);
        await datasetWriter.AppendAsync(
            new FeedbackDatasetRow(
                entry.Id,
                entry.TurnId,
                entry.CreatedAt,
                entry.Rating,
                entry.Comment,
                entry.CorrectedAnswer,
                body.AgentName,
                body.AnswerSource,
                employeeKeyHasher.Hash(employee.EmployeeId)),
            cancellationToken).ConfigureAwait(false);
        var forwarded = await TryForwardToAgentAsync(body, config, httpClientFactory, cancellationToken).ConfigureAwait(false);

        return Results.Created($"/v1/feedback/{entry.Id}", new
        {
            id = entry.Id,
            turn_id = entry.TurnId,
            rating = entry.Rating,
            created_at = entry.CreatedAt,
            agent_name = body.AgentName,
            forwarded_to_agent = forwarded
        });
    }

    private static async Task<bool> TryForwardToAgentAsync(
        FeedbackRequestBody body,
        IConfigSnapshotProvider config,
        IHttpClientFactory httpClientFactory,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(body.AgentName))
            return false;

        AgentOptions? agent = null;
        foreach (var configured in config.Current.Agents.Agents)
        {
            if (string.Equals(configured.Name, body.AgentName, StringComparison.OrdinalIgnoreCase))
            {
                agent = configured;
                break;
            }
        }
        if (agent is null)
            return false;

        if (!agent.ExtraParameters.TryGetValue("feedback_endpoint", out var endpoint) ||
            string.IsNullOrWhiteSpace(endpoint))
            return false;

        var payload = new
        {
            turn_id = body.TurnId,
            rating = body.Rating,
            kind = body.CorrectedAnswer is { Length: > 0 }
                ? "correct"
                : body.Rating == 1 ? "like" : body.Rating == -1 ? "dislike" : "comment",
            comment = body.Comment,
            corrected_answer = body.CorrectedAnswer,
            answer_source = body.AnswerSource,
            agent_name = body.AgentName
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        ApplyAgentAuth(request, agent);

        using var response = await httpClientFactory
            .CreateClient(AgentClient.HttpClientName)
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return response.IsSuccessStatusCode;
    }

    private static void ApplyAgentAuth(HttpRequestMessage request, AgentOptions agent)
    {
        if (!string.Equals(agent.Auth, AgentAuthModes.ApiKey, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(agent.ApiKey))
            return;

        var header = agent.ExtraParameters.TryGetValue("api_key_header", out var configured) &&
                     !string.IsNullOrWhiteSpace(configured)
            ? configured.Trim()
            : "X-Api-Key";

        if (string.Equals(header, "Authorization", StringComparison.OrdinalIgnoreCase))
        {
            var scheme = agent.ExtraParameters.TryGetValue("authorization_scheme", out var configuredScheme) &&
                         configuredScheme is not null
                ? configuredScheme
                : "Bearer";
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, agent.ApiKey);
            return;
        }

        request.Headers.TryAddWithoutValidation(header, agent.ApiKey);
    }
}
