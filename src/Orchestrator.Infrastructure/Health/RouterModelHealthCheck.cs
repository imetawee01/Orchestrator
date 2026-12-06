using Microsoft.Extensions.Diagnostics.HealthChecks;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Llm;

namespace Orchestrator.Infrastructure.Health;

public sealed class RouterModelHealthCheck : IHealthCheck
{
    private readonly IConfigSnapshotProvider _config;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly bool _skip;

    public RouterModelHealthCheck(
        IConfigSnapshotProvider config,
        IHttpClientFactory httpClientFactory,
        bool skip = false)
    {
        _config = config;
        _httpClientFactory = httpClientFactory;
        _skip = skip;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (_skip)
            return HealthCheckResult.Healthy("Router model check skipped.");

        try
        {
            var snap = _config.Current;
            var routingModel = snap.Orchestrator.Routing.Model;
            if (!snap.Orchestrator.Models.TryGetValue(routingModel, out var model))
                return HealthCheckResult.Unhealthy($"Router model '{routingModel}' is not configured.");

            var client = _httpClientFactory.CreateClient(OpenAiCompatibleRouterLlm.HttpClientName);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(model.TimeoutS, 1, 5)));

            var url = Combine(model.BaseUrl, "models");
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(model.ApiKey))
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + model.ApiKey);

            using var response = await client.SendAsync(request, cts.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return HealthCheckResult.Healthy($"Router model endpoint OK ({(int)response.StatusCode}).");

            // Some OpenAI-compatible servers omit /models; treat any HTTP response as reachable.
            if ((int)response.StatusCode is >= 400 and < 500)
                return HealthCheckResult.Healthy($"Router model endpoint reachable ({(int)response.StatusCode}).");

            return HealthCheckResult.Unhealthy($"Router model HTTP {(int)response.StatusCode}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Router model timed out.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Router model unreachable.", ex);
        }
    }

    private static string Combine(string baseUrl, string relative)
    {
        var trimmed = baseUrl.TrimEnd('/');
        return trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{trimmed}/{relative}"
            : $"{trimmed}/v1/{relative}";
    }
}
