using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Contracts;
using Orchestrator.Core.Routing;

namespace Orchestrator.Infrastructure.Agents;

public sealed class AgentClient : IAgentInvoker
{
    public const string HttpClientName = "orchestrator-agents";
    public const string ConsumerEmailHeader = "X-Consumer-Email";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAgentCircuitBreaker _circuitBreaker;
    private readonly ILogger<AgentClient> _logger;

    public AgentClient(
        IHttpClientFactory httpClientFactory,
        IAgentCircuitBreaker circuitBreaker,
        ILogger<AgentClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _circuitBreaker = circuitBreaker;
        _logger = logger;
    }

    public async Task<AgentResponse> InvokeAsync(
        AgentOptions agent,
        AgentRequest request,
        string? userAccessToken,
        CancellationToken cancellationToken = default)
    {
        if (_circuitBreaker.IsOpen(agent.Name))
        {
            return new AgentResponse(
                AgentStatuses.CircuitOpen,
                "This service is temporarily unavailable. Please try again shortly.",
                null,
                null,
                null);
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);

        var attempts = 1 + (agent.Writes ? 0 : Math.Max(0, agent.Retries));
        Exception? lastError = null;

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Hard-cap so a misconfigured timeout_s (e.g. 600) cannot freeze the chat UI for minutes.
            var timeoutSeconds = Math.Clamp(agent.TimeoutS, 1, 120);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                using var httpRequest = CreateRequest(agent, request, userAccessToken);
                using var response = await client.SendAsync(httpRequest, timeoutCts.Token).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Agent {Agent} returned HTTP {Status}: {Body}",
                        agent.Name,
                        (int)response.StatusCode,
                        Truncate(body));

                    if (IsTransient(response.StatusCode) && attempt < attempts)
                    {
                        _circuitBreaker.RecordFailure(agent.Name);
                        continue;
                    }

                    _circuitBreaker.RecordFailure(agent.Name);
                    return AgentResponse.Error(FormatHttpError((int)response.StatusCode, body));
                }

                var parsed = AgentResponse.TryParse(body, out var error);
                if (parsed is null)
                {
                    _logger.LogWarning("Agent {Agent} returned malformed JSON: {Error}; body={Body}",
                        agent.Name, error, Truncate(body));
                    _circuitBreaker.RecordFailure(agent.Name);
                    return AgentResponse.Error(
                        $"The agent returned an invalid response. {error} Body: {Truncate(body, 240)}");
                }

                _circuitBreaker.RecordSuccess(agent.Name);
                return parsed;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _circuitBreaker.RecordFailure(agent.Name);
                return new AgentResponse(AgentStatuses.Timeout, "The agent timed out.", null, null, null);
            }
            catch (HttpRequestException ex) when (attempt < attempts)
            {
                lastError = ex;
                _circuitBreaker.RecordFailure(agent.Name);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Agent {Agent} network failure", agent.Name);
                _circuitBreaker.RecordFailure(agent.Name);
                return AgentResponse.Error($"The agent could not be reached. {ex.Message}");
            }
        }

        _logger.LogWarning(lastError, "Agent {Agent} failed after retries", agent.Name);
        return AgentResponse.Error("The agent could not be reached.");
    }

    private static HttpRequestMessage CreateRequest(
        AgentOptions agent,
        AgentRequest request,
        string? userAccessToken)
    {
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, agent.Endpoint)
        {
            Content = new StringContent(
                BuildRequestJson(agent, request),
                Encoding.UTF8,
                "application/json")
        };

        httpRequest.Headers.TryAddWithoutValidation("X-Turn-Id", request.TurnId);
        httpRequest.Headers.TryAddWithoutValidation("X-Session-Id", request.SessionId);

        ApplyConsumerEmailHeader(httpRequest, agent, request);

        if (string.Equals(agent.Auth, AgentAuthModes.ForwardUserToken, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(userAccessToken))
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userAccessToken);
        }
        else if (string.Equals(agent.Auth, AgentAuthModes.ApiKey, StringComparison.OrdinalIgnoreCase)
                 && !string.IsNullOrWhiteSpace(agent.ApiKey))
        {
            ApplyApiKey(httpRequest, agent);
        }

        return httpRequest;
    }

    public static void ApplyConsumerEmailHeader(HttpRequestMessage httpRequest, AgentOptions agent, AgentRequest request)
    {
        if (!IsRagerStyle(agent))
            return;

        var email = ResolveRequesterEmail(request);
        if (string.IsNullOrWhiteSpace(email))
            return;

        var header = ConsumerEmailHeader;
        if (agent.ExtraParameters.TryGetValue("consumer_email_header", out var configured) &&
            !string.IsNullOrWhiteSpace(configured) &&
            !configured.Contains("value_kind", StringComparison.OrdinalIgnoreCase))
        {
            header = configured.Trim();
        }

        httpRequest.Headers.TryAddWithoutValidation(header, email);
    }

    /// <summary>
    /// Spec field is <c>request</c>; many real agents expect <c>message</c>/<c>query</c>/etc.
    /// RAGER / knowledge-api use <c>request_style: rager</c> → { question, category?, sessionId?, email? }.
    /// Thiqah Self-Service tickets use <c>request_style: thiqah_chat</c>.
    /// </summary>
    public static string BuildRequestJson(AgentOptions agent, AgentRequest request)
    {
        if (IsRagerStyle(agent))
            return BuildRagerRequestJson(agent, request);

        if (IsThiqahChatStyle(agent))
            return BuildThiqahChatRequestJson(request);

        var payload = new Dictionary<string, object?>
        {
            ["request"] = request.Request,
            ["message"] = request.Request,
            ["query"] = request.Request,
            ["question"] = request.Request,
            ["prompt"] = request.Request,
            ["text"] = request.Request,
            ["confirmed_action_id"] = request.ConfirmedActionId,
            ["session_id"] = request.SessionId,
            ["turn_id"] = request.TurnId,
            ["locale"] = request.Locale
        };

        if (agent.ExtraParameters.TryGetValue("request_field", out var field) &&
            !string.IsNullOrWhiteSpace(field))
        {
            payload[field] = request.Request;
        }

        return JsonSerializer.Serialize(payload, AgentResponse.JsonOptions);
    }

    private static bool IsRagerStyle(AgentOptions agent) =>
        agent.ExtraParameters.TryGetValue("request_style", out var style) &&
        style is not null &&
        (style.Equals("rager", StringComparison.OrdinalIgnoreCase) ||
         style.Equals("allapis", StringComparison.OrdinalIgnoreCase) ||
         style.Equals("knowledge_api", StringComparison.OrdinalIgnoreCase));

    private static bool IsThiqahChatStyle(AgentOptions agent) =>
        agent.ExtraParameters.TryGetValue("request_style", out var style) &&
        style is not null &&
        (style.Equals("thiqah_chat", StringComparison.OrdinalIgnoreCase) ||
         style.Equals("tickets", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// knowledge-api /ask body — question (+ optional category, sessionId, email).
    /// </summary>
    public static string BuildRagerRequestJson(AgentOptions agent, AgentRequest request)
    {
        var payload = new Dictionary<string, object?>
        {
            ["question"] = request.Request
        };

        if (agent.ExtraParameters.TryGetValue("category", out var category) &&
            !string.IsNullOrWhiteSpace(category))
        {
            payload["category"] = category.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.AgentSessionId))
            payload["sessionId"] = request.AgentSessionId;

        var email = ResolveRequesterEmail(request);
        if (!string.IsNullOrWhiteSpace(email))
            payload["email"] = email;

        return JsonSerializer.Serialize(payload, AgentResponse.JsonOptions);
    }

    /// <summary>
  /// Thiqah Self-Service agent chat — message, conversationId, user { email, name, externalId }.
    /// </summary>
    public static string BuildThiqahChatRequestJson(AgentRequest request)
    {
        var email = ResolveRequesterEmail(request);
        var externalId = request.RequesterExternalId?.Trim();
        var name = string.IsNullOrWhiteSpace(request.RequesterDisplayName)
            ? email ?? externalId ?? "User"
            : request.RequesterDisplayName.Trim();

        var payload = new Dictionary<string, object?>
        {
            ["message"] = request.Request,
            ["conversationId"] = request.AgentSessionId,
            ["user"] = new Dictionary<string, object?>
            {
                ["email"] = email,
                ["name"] = name,
                ["externalId"] = externalId ?? email ?? name
            }
        };

        return JsonSerializer.Serialize(payload, AgentResponse.JsonOptions);
    }

    internal static string? ResolveRequesterEmail(AgentRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.RequesterEmail))
            return request.RequesterEmail.Trim();

        var externalId = request.RequesterExternalId;
        if (!string.IsNullOrWhiteSpace(externalId) && externalId.Contains('@', StringComparison.Ordinal))
            return externalId.Trim();

        return null;
    }

    private static void ApplyApiKey(HttpRequestMessage httpRequest, AgentOptions agent)
    {
        var header = "X-Api-Key";
        if (agent.ExtraParameters.TryGetValue("api_key_header", out var configured) &&
            !string.IsNullOrWhiteSpace(configured) &&
            !configured.Contains("value_kind", StringComparison.OrdinalIgnoreCase))
        {
            header = configured.Trim();
        }

        if (string.Equals(header, "Authorization", StringComparison.OrdinalIgnoreCase))
        {
            var scheme = "Bearer";
            if (agent.ExtraParameters.TryGetValue("authorization_scheme", out var configuredScheme) &&
                configuredScheme is not null)
            {
                scheme = configuredScheme;
            }

            if (string.IsNullOrWhiteSpace(scheme))
                httpRequest.Headers.TryAddWithoutValidation("Authorization", agent.ApiKey);
            else
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue(scheme, agent.ApiKey);
            return;
        }

        httpRequest.Headers.TryAddWithoutValidation(header, agent.ApiKey);
    }

    private static string FormatHttpError(int status, string body)
    {
        var detail = Truncate(body, 280);
        if (string.IsNullOrWhiteSpace(detail))
            return $"The agent returned HTTP {status}.";

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("answer", out var answer) &&
                answer.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(answer.GetString()))
            {
                return $"HTTP {status}: {answer.GetString()}";
            }

            if (doc.RootElement.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(message.GetString()))
            {
                return $"HTTP {status}: {message.GetString()}";
            }
        }
        catch (JsonException)
        {
            // fall through
        }

        return $"HTTP {status}: {detail}";
    }

    private static string Truncate(string value, int max = 400) =>
        string.IsNullOrEmpty(value) ? value
        : value.Length <= max ? value
        : value[..max] + "…";

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
}