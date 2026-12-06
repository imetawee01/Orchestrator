using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Infrastructure.Llm;

/// <summary>
/// Calls a local OpenAI-compatible endpoint (vLLM) without automatic function invocation.
/// The orchestrator owns the tool loop.
/// </summary>
public sealed class OpenAiCompatibleRouterLlm : IRouterLlm
{
    public const string HttpClientName = "router-llm";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfigSnapshotProvider _config;
    private readonly ILogger<OpenAiCompatibleRouterLlm> _logger;

    public OpenAiCompatibleRouterLlm(
        IHttpClientFactory httpClientFactory,
        IConfigSnapshotProvider config,
        ILogger<OpenAiCompatibleRouterLlm> logger)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    public async Task<RouterLlmResult> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<AgentToolSchema> tools,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken cancellationToken = default)
    {
        var snap = _config.Current;
        var routing = snap.Orchestrator.Routing;
        if (!snap.Orchestrator.Models.TryGetValue(routing.Model, out var model))
            throw new InvalidOperationException($"Router model '{routing.Model}' is not configured.");

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model.Model,
            ["temperature"] = model.Temperature,
            ["max_tokens"] = model.MaxTokens,
            ["messages"] = BuildMessages(systemPrompt, messages),
            ["tools"] = tools.Select(ToTool).ToArray(),
            ["tool_choice"] = "auto"
        };

        var client = _httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, Combine(model.BaseUrl, "chat/completions"))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(model.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", model.ApiKey);

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Router LLM HTTP {Status}: {Body}", (int)response.StatusCode, Truncate(body));
            var detail = TryExtractError(body);
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(detail)
                    ? $"Router LLM returned HTTP {(int)response.StatusCode}."
                    : $"Router LLM HTTP {(int)response.StatusCode}: {detail}");
        }

        return ParseCompletion(body);
    }

    internal static RouterLlmResult ParseCompletion(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var choice = root.GetProperty("choices")[0];
        var message = choice.GetProperty("message");

        string? text = null;
        if (message.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
            text = contentEl.GetString();

        var toolCalls = new List<RouterToolCall>();
        if (message.TryGetProperty("tool_calls", out var toolCallsEl) &&
            toolCallsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var tc in toolCallsEl.EnumerateArray())
            {
                var id = tc.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                var fn = tc.GetProperty("function");
                var name = fn.GetProperty("name").GetString() ?? string.Empty;
                var args = fn.TryGetProperty("arguments", out var argsEl) ? argsEl.GetString() ?? "{}" : "{}";
                toolCalls.Add(new RouterToolCall(id, name, args));
            }
        }

        int? promptTokens = null;
        int? completionTokens = null;
        if (root.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("prompt_tokens", out var p))
                promptTokens = p.GetInt32();
            if (usage.TryGetProperty("completion_tokens", out var c))
                completionTokens = c.GetInt32();
        }

        return new RouterLlmResult(text, toolCalls, promptTokens, completionTokens);
    }

    private static object[] BuildMessages(string systemPrompt, IReadOnlyList<(string Role, string Content)> messages)
    {
        var list = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        foreach (var (role, content) in messages)
        {
            list.Add(new
            {
                role = string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                content
            });
        }

        return list.ToArray();
    }

    private static object ToTool(AgentToolSchema schema) => new
    {
        type = "function",
        function = new
        {
            name = schema.Name,
            description = schema.Description,
            parameters = new
            {
                type = "object",
                properties = schema.Parameters.ToDictionary(
                    p => p.Name,
                    p => (object)new { type = p.Type, description = p.Description }),
                required = schema.Parameters.Where(p => p.Required).Select(p => p.Name).ToArray()
            }
        }
    };

    private static Uri Combine(string baseUrl, string relative)
    {
        var trimmed = baseUrl.TrimEnd('/') + "/";
        return new Uri(new Uri(trimmed), relative);
    }

    private static string? TryExtractError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object &&
                    err.TryGetProperty("message", out var msg) &&
                    msg.ValueKind == JsonValueKind.String)
                    return msg.GetString();

                if (err.ValueKind == JsonValueKind.String)
                    return err.GetString();
            }

            if (doc.RootElement.TryGetProperty("message", out var top) &&
                top.ValueKind == JsonValueKind.String)
                return top.GetString();
        }
        catch (JsonException)
        {
            // ignore
        }

        return Truncate(body);
    }

    private static string Truncate(string value) =>
        value.Length <= 500 ? value : value[..500] + "…";
}
