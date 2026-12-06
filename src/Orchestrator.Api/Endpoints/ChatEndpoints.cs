using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Orchestrator.Api.Auth;
using Orchestrator.Api.Tracing;
using Orchestrator.Core.Auth;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Feedback;
using Orchestrator.Core.Observability;
using Orchestrator.Core.Routing;
using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Endpoints;

public static class ChatEndpoints
{
    public static RouteGroupBuilder MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1").RequireAuthorization()
            .AddEndpointFilter(FeatureAccess.Filter)
            .RequiresFeature(OrchestratorFeatures.Chat);
        group.MapPost("/chat", ChatAsync);
        return group;
    }

    private static async Task<IResult> ChatAsync(
        HttpContext httpContext,
        ChatRequestBody body,
        RoutingLoop routingLoop,
        IConfigSnapshotProvider config,
        ITurnOwnershipStore turnOwnership,
        ITraceWriter traceWriter,
        OrchestratorMetrics metrics,
        IEmployeeKeyHasher employeeKeyHasher,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var employee = httpContext.User.ToEmployeePrincipal(httpContext);
        if (employee is null)
            return Results.Unauthorized();

        if (body is null || string.IsNullOrWhiteSpace(body.Message))
            return Results.BadRequest(new { code = "invalid_request", message = "message is required." });

        var stream = !string.Equals(
            httpContext.Request.Query["stream"],
            "false",
            StringComparison.OrdinalIgnoreCase);

        var snap = config.Current;
        var routingConfig = new RoutingConfig
        {
            Orchestrator = snap.Orchestrator,
            Agents = snap.Agents,
            Quotas = snap.Quotas,
            SystemPromptTemplate = snap.SystemPromptTemplate,
            ConfigVersion = snap.ConfigVersion,
            PromptVersion = snap.PromptVersion
        };

        var routingRequest = new RoutingRequest(
            employee,
            body.Message,
            body.SessionId,
            body.Locale,
            Stream: stream);

        var logger = loggerFactory.CreateLogger("Orchestrator.Chat");
        var employeeKey = employeeKeyHasher.Hash(employee.EmployeeId);

        if (!stream)
        {
            var result = await routingLoop.RunAsync(routingConfig, routingRequest, null, cancellationToken)
                .ConfigureAwait(false);
            using (logger.BeginScope(LogScopes.ForTurn(result.TurnId, result.SessionId, employeeKey)))
            {
                logger.LogInformation(
                    "Turn completed with outcome {Outcome} source {AnswerSource} tools [{Tools}] in {LatencyMs}ms",
                    result.Outcome,
                    ResolveAnswerSource(result),
                    string.Join(',', result.ToolCalls.Select(t => t.AgentName)),
                    result.LatencyMs);
            }

            metrics.RecordTurn(result);
            TraceEnqueue.TryEnqueue(traceWriter, config, result, employee);
            return ToJsonResult(result, turnOwnership, employee.EmployeeId);
        }

        return TypedResults.ServerSentEvents(StreamChatAsync(
            routingLoop,
            routingConfig,
            routingRequest,
            turnOwnership,
            traceWriter,
            config,
            metrics,
            logger,
            employeeKey,
            employee,
            cancellationToken));
    }

    private static async IAsyncEnumerable<SseItem<object>> StreamChatAsync(
        RoutingLoop routingLoop,
        RoutingConfig routingConfig,
        RoutingRequest routingRequest,
        ITurnOwnershipStore turnOwnership,
        ITraceWriter traceWriter,
        IConfigSnapshotProvider config,
        OrchestratorMetrics metrics,
        ILogger logger,
        string employeeKey,
        EmployeePrincipal employee,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<RoutingStreamEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true
        });

        var sink = new ChannelRoutingEventSink(channel.Writer);
        var runTask = routingLoop.RunAsync(routingConfig, routingRequest, sink, cancellationToken);

        _ = CompleteChannelAsync(runTask, channel.Writer);

        await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return new SseItem<object>(evt.Payload, eventType: evt.EventType);
        }

        var (ok, result, error) = await AwaitRoutingResultAsync(runTask).ConfigureAwait(false);
        if (!ok || result is null)
        {
            yield return new SseItem<object>(
                error ?? new ErrorEventPayload("internal_error", "Something went wrong. Please try again."),
                eventType: SseEventTypes.Error);
            yield break;
        }

        using (logger.BeginScope(LogScopes.ForTurn(result.TurnId, result.SessionId, employeeKey)))
        {
            logger.LogInformation(
                "Turn completed with outcome {Outcome} source {AnswerSource} tools [{Tools}] in {LatencyMs}ms",
                result.Outcome,
                ResolveAnswerSource(result),
                string.Join(',', result.ToolCalls.Select(t => t.AgentName)),
                result.LatencyMs);
        }

        metrics.RecordTurn(result);
        TraceEnqueue.TryEnqueue(traceWriter, config, result, employee);

        if (result.Outcome is TurnOutcomes.QuotaExceeded)
        {
            yield return new SseItem<object>(
                new ErrorEventPayload("quota_exceeded", result.Answer),
                eventType: SseEventTypes.Error);
            yield break;
        }

        if (OrchestratorMetrics.IsInFlightRejection(result))
        {
            yield return new SseItem<object>(
                new ErrorEventPayload("in_flight", result.Answer),
                eventType: SseEventTypes.Error);
            yield break;
        }

        turnOwnership.Remember(result.TurnId, employee.EmployeeId);
        yield return new SseItem<object>(
            ToDonePayload(result),
            eventType: SseEventTypes.Done);
    }

    private static DoneEventPayload ToDonePayload(RoutingResult result) =>
        new(
            result.TurnId,
            result.SessionId,
            result.RemainingQuota,
            result.Sources,
            result.Outcome,
            result.Hops,
            ResolveAnswerSource(result),
            result.LatencyMs,
            result.Answer,
            ToToolSummaries(result),
            result.Citations);

    private static string ResolveAnswerSource(RoutingResult result)
    {
        if (result.ToolCalls.Count > 0)
            return $"agent:{result.ToolCalls[^1].AgentName}";
        return result.Outcome is TurnOutcomes.OutOfScope ? "orchestrator" : "router";
    }

    private static IReadOnlyList<ToolCallSummary> ToToolSummaries(RoutingResult result) =>
        result.ToolCalls
            .Select(t => new ToolCallSummary(t.Seq, t.AgentName, t.RequestText, t.Status, t.LatencyMs))
            .ToList();

    private static async Task<(bool Ok, RoutingResult? Result, ErrorEventPayload? Error)> AwaitRoutingResultAsync(
        Task<RoutingResult> runTask)
    {
        try
        {
            var result = await runTask.ConfigureAwait(false);
            return (true, result, null);
        }
        catch (Exception ex)
        {
            var message = string.IsNullOrWhiteSpace(ex.Message)
                ? "Something went wrong. Please try again."
                : ex.Message;
            return (false, null, new ErrorEventPayload("internal_error", message));
        }
    }

    private static async Task CompleteChannelAsync(
        Task runTask,
        ChannelWriter<RoutingStreamEvent> writer)
    {
        try
        {
            await runTask.ConfigureAwait(false);
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private static IResult ToJsonResult(
        RoutingResult result,
        ITurnOwnershipStore turnOwnership,
        string employeeId)
    {
        if (result.Outcome is TurnOutcomes.QuotaExceeded)
        {
            return Results.Json(
                new
                {
                    code = "quota_exceeded",
                    message = result.Answer,
                    remaining_quota = result.RemainingQuota
                },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        if (OrchestratorMetrics.IsInFlightRejection(result))
        {
            return Results.Json(
                new { code = "in_flight", message = result.Answer },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        turnOwnership.Remember(result.TurnId, employeeId);

        return Results.Json(new ChatResponseBody(
            result.TurnId,
            result.SessionId,
            result.Answer,
            result.Outcome,
            result.RemainingQuota,
            result.Sources,
            result.Confirmation,
            result.Hops,
            ResolveAnswerSource(result),
            result.LatencyMs,
            ToToolSummaries(result),
            result.Citations));
    }
}
