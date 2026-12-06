using System.Text.Json;
using Microsoft.Extensions.Logging;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Infrastructure.Llm;

public interface IRouterModelCatalog
{
    Task<IReadOnlyList<string>> ListInstalledAsync(
        string? baseUrlOverride = null,
        string? apiKeyOverride = null,
        CancellationToken cancellationToken = default);
}

public sealed class RouterModelCatalog : IRouterModelCatalog
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfigSnapshotProvider _config;
    private readonly ILogger<RouterModelCatalog> _logger;

    public RouterModelCatalog(
        IHttpClientFactory httpClientFactory,
        IConfigSnapshotProvider config,
        ILogger<RouterModelCatalog> logger)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>> ListInstalledAsync(
        string? baseUrlOverride = null,
        string? apiKeyOverride = null,
        CancellationToken cancellationToken = default)
    {
        var snap = _config.Current;
        var routingKey = snap.Orchestrator.Routing.Model;
        if (!snap.Orchestrator.Models.TryGetValue(routingKey, out var modelCfg))
            modelCfg = snap.Orchestrator.Models.Values.FirstOrDefault();

        var baseUrl = string.IsNullOrWhiteSpace(baseUrlOverride)
            ? modelCfg?.BaseUrl
            : baseUrlOverride;
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Router base URL is not configured.");

        var apiKey = !string.IsNullOrWhiteSpace(apiKeyOverride) && apiKeyOverride != "[REDACTED]"
            ? apiKeyOverride
            : modelCfg?.ApiKey;

        var client = _httpClientFactory.CreateClient(OpenAiCompatibleRouterLlm.HttpClientName);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(modelCfg?.TimeoutS ?? 15, 3, 30)));

        // Prefer OpenAI-compatible /models; fall back to Ollama /api/tags.
        var openAiUrl = Combine(baseUrl, "models");
        var names = await TryFetchOpenAiModelsAsync(client, openAiUrl, apiKey, cts.Token).ConfigureAwait(false);
        if (names.Count > 0)
            return names;

        var ollamaUrl = ToOllamaTagsUrl(baseUrl);
        names = await TryFetchOllamaTagsAsync(client, ollamaUrl, cts.Token).ConfigureAwait(false);
        if (names.Count > 0)
            return names;

        _logger.LogWarning("No models returned from {OpenAiUrl} or {OllamaUrl}", openAiUrl, ollamaUrl);
        return [];
    }

    private async Task<List<string>> TryFetchOpenAiModelsAsync(
        HttpClient client,
        Uri url,
        string? apiKey,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("OpenAI models list HTTP {Status}: {Body}", (int)response.StatusCode, Truncate(body));
                return [];
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                return [];

            return data.EnumerateArray()
                .Select(el => el.TryGetProperty("id", out var id) ? id.GetString() : null)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogDebug(ex, "OpenAI models list failed for {Url}", url);
            return [];
        }
    }

    private async Task<List<string>> TryFetchOllamaTagsAsync(
        HttpClient client,
        Uri url,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return [];

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
                return [];

            return models.EnumerateArray()
                .Select(el =>
                {
                    if (el.TryGetProperty("name", out var name))
                        return name.GetString();
                    if (el.TryGetProperty("model", out var model))
                        return model.GetString();
                    return null;
                })
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogDebug(ex, "Ollama tags list failed for {Url}", url);
            return [];
        }
    }

    private static Uri Combine(string baseUrl, string relative)
    {
        var trimmed = baseUrl.TrimEnd('/') + "/";
        return new Uri(new Uri(trimmed), relative);
    }

    private static Uri ToOllamaTagsUrl(string baseUrl)
    {
        var uri = new Uri(baseUrl.TrimEnd('/') + "/");
        // http://host:11434/v1 → http://host:11434/api/tags
        var builder = new UriBuilder(uri.Scheme, uri.Host, uri.Port, "/api/tags");
        return builder.Uri;
    }

    private static string Truncate(string value) =>
        value.Length <= 300 ? value : value[..300] + "…";
}
