using System.Text.Json;
using Orchestrator.Infrastructure.Auth;

namespace Orchestrator.Api.Endpoints;

public static class ApiDocsCatalog
{
    public sealed record ApiDocItem(
        string Id,
        string Group,
        string Name,
        string Description,
        string Method,
        string Path,
        object? SampleBody,
        string Curl);

    public static IReadOnlyList<ApiDocItem> Build()
    {
        var emailHeader = ApiKeyDefaults.UserEmailHeader;
        return
        [
            Item("chat", "Chat", "Send chat message (JSON)",
                "Send a user message and get a JSON turn response. Use stream=false.",
                "POST", "/v1/chat?stream=false",
                new { message = "What is the remote work policy?", session_id = (string?)null, locale = "en" },
                emailHeader),

            Item("chat_sse", "Chat", "Send chat message (SSE)",
                "Same as chat but streams server-sent events. Omit stream or set stream=true.",
                "POST", "/v1/chat",
                new { message = "Open an IT support ticket", session_id = (string?)null },
                emailHeader),

            Item("session_delete", "Session", "Reset conversation session",
                "Clears the sticky chat session for the requester email.",
                "DELETE", "/v1/session", null, emailHeader),

            Item("quota_get", "Quota", "Get remaining quota",
                "Returns daily quota usage for the requester email.",
                "GET", "/v1/quota", null, emailHeader),

            Item("feedback", "Feedback", "Submit feedback",
                "Like/dislike or correct an answer for a turn owned by the requester.",
                "POST", "/v1/feedback",
                new { turn_id = "00000000-0000-0000-0000-000000000000", rating = 1, comment = "Helpful", corrected_answer = (string?)null, agent_name = (string?)null },
                emailHeader),

            Item("auth_me", "Auth", "Current requester identity",
                "Returns employee_id/display_name/roles derived from X-User-Email + API key roles.",
                "GET", "/auth/me", null, emailHeader),

            Item("admin_config", "Admin", "Get effective config (redacted)",
                "Returns the effective orchestrator configuration with secrets redacted.",
                "GET", "/admin/config", null, emailHeader),

            Item("admin_reload", "Admin", "Reload config from disk",
                "Hot-reloads YAML config files.",
                "POST", "/admin/reload", null, emailHeader),

            Item("admin_orchestrator_get", "Admin", "Get orchestrator settings",
                "Returns orchestrator.yaml (redacted).",
                "GET", "/admin/orchestrator", null, emailHeader),

            Item("admin_orchestrator_put", "Admin", "Update orchestrator settings",
                "Replaces orchestrator configuration JSON.",
                "PUT", "/admin/orchestrator",
                new { note = "Pass the full orchestrator config object from GET /admin/orchestrator" },
                emailHeader),

            Item("admin_models", "Admin", "List available models",
                "Lists models from the router base URL.",
                "GET", "/admin/models/available", null, emailHeader),

            Item("admin_quotas_get", "Admin", "Get quotas",
                "Returns quotas.yaml content.",
                "GET", "/admin/quotas", null, emailHeader),

            Item("admin_quotas_put", "Admin", "Update quotas",
                "Replaces quotas configuration.",
                "PUT", "/admin/quotas",
                new { timezone = "Asia/Riyadh", default_daily_requests = 50 },
                emailHeader),

            Item("admin_prompt_get", "Admin", "Get system prompt",
                "Returns the orchestrator system prompt text.",
                "GET", "/admin/prompt", null, emailHeader),

            Item("admin_prompt_put", "Admin", "Update system prompt",
                "Saves the orchestrator system prompt (text/plain body).",
                "PUT", "/admin/prompt",
                "You are the Employee Assistant...",
                emailHeader,
                contentType: "text/plain"),

            Item("admin_agents_get", "Admin", "List agents",
                "Returns configured agents (secrets redacted).",
                "GET", "/admin/agents", null, emailHeader),

            Item("admin_agents_put", "Admin", "Replace all agents",
                "Replaces the full agents list.",
                "PUT", "/admin/agents",
                new { agents = Array.Empty<object>() },
                emailHeader),

            Item("admin_agent_get", "Admin", "Get one agent",
                "Returns a single agent by name.",
                "GET", "/admin/agents/knowledge", null, emailHeader),

            Item("admin_agent_put", "Admin", "Upsert one agent",
                "Creates or updates an agent definition.",
                "PUT", "/admin/agents/knowledge",
                new { name = "knowledge", display_name = "Knowledge", enabled = true, endpoint = "https://example/ask" },
                emailHeader),

            Item("admin_agent_delete", "Admin", "Delete one agent",
                "Deletes an agent by name.",
                "DELETE", "/admin/agents/knowledge", null, emailHeader),

            Item("admin_agent_test", "Admin", "Test agent connectivity",
                "Sends a test invocation to the named agent.",
                "POST", "/admin/agents/knowledge/test",
                new { message = "ping" },
                emailHeader),

            Item("admin_versions", "Admin", "List config versions",
                "Returns saved config version history.",
                "GET", "/admin/config/versions", null, emailHeader),

            Item("admin_rollback", "Admin", "Rollback config version",
                "Restores a previous config version.",
                "POST", "/admin/config/rollback/1", null, emailHeader),

            Item("admin_routing_eval", "Admin", "Run routing eval",
                "Runs the routing evaluation suite.",
                "POST", "/admin/routing-eval", null, emailHeader),

            Item("admin_api_keys_list", "Admin", "List API keys",
                "Lists integration API keys (secret never returned).",
                "GET", "/admin/api-keys", null, emailHeader),

            Item("admin_api_keys_create", "Admin", "Create API key",
                "Creates a new integration API key. The full token is returned once.",
                "POST", "/admin/api-keys",
                new { name = "Partner integration", roles = new[] { "employee", "assistant_admin" } },
                emailHeader),

            Item("admin_api_keys_revoke", "Admin", "Revoke API key",
                "Revokes an API key by id.",
                "DELETE", "/admin/api-keys/00000000-0000-0000-0000-000000000000", null, emailHeader),

            Item("admin_api_docs", "Admin", "Get API docs / curl catalog",
                "Returns this catalog of actions and curl examples.",
                "GET", "/admin/api-docs", null, emailHeader),
        ];
    }

    private static ApiDocItem Item(
        string id,
        string group,
        string name,
        string description,
        string method,
        string path,
        object? sampleBody,
        string emailHeader,
        string contentType = "application/json")
    {
        var curl = BuildCurl(method, path, sampleBody, emailHeader, contentType);
        return new ApiDocItem(id, group, name, description, method, path, sampleBody, curl);
    }

    private static string BuildCurl(
        string method,
        string path,
        object? sampleBody,
        string emailHeader,
        string contentType)
    {
        var lines = new List<string>
        {
            $"curl -X {method} '{{{{BASE_URL}}}}{path}' \\",
            "  -H 'Authorization: Bearer {{API_KEY}}' \\",
            $"  -H '{emailHeader}: {{{{USER_EMAIL}}}}'"
        };

        if (sampleBody is null)
            return string.Join('\n', lines);

        lines[^1] = lines[^1] + " \\";
        if (sampleBody is string plain)
        {
            lines.Add($"  -H 'Content-Type: {contentType}' \\");
            var escaped = plain.Replace("'", "'\\''");
            lines.Add($"  -d '{escaped}'");
        }
        else
        {
            lines.Add("  -H 'Content-Type: application/json' \\");
            var json = JsonSerializer.Serialize(sampleBody, JsonOptions);
            lines.Add($"  -d '{json.Replace("'", "'\\''")}'");
        }

        return string.Join('\n', lines);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}
