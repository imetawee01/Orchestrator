using Microsoft.Extensions.Options;

namespace Orchestrator.Core.Configuration.Validators;

public sealed class AgentsOptionsValidator : IValidateOptions<AgentsOptions>
{
    public ValidateOptionsResult Validate(string? name, AgentsOptions options)
    {
        var failures = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < options.Agents.Count; i++)
        {
            var agent = options.Agents[i];
            var prefix = $"agents[{i}]";

            if (string.IsNullOrWhiteSpace(agent.Name))
            {
                failures.Add($"{prefix}.name is required.");
                continue;
            }

            if (!agent.IsValidName())
                failures.Add($"{prefix}.name '{agent.Name}' must match [a-z0-9_].");

            if (!seen.Add(agent.Name))
                failures.Add($"{prefix}.name '{agent.Name}' is duplicated.");

            if (string.IsNullOrWhiteSpace(agent.DisplayName))
                failures.Add($"{prefix}.display_name is required.");

            if (string.IsNullOrWhiteSpace(agent.Description))
                failures.Add($"{prefix}.description is required.");

            if (string.IsNullOrWhiteSpace(agent.Endpoint) ||
                !Uri.TryCreate(agent.Endpoint, UriKind.Absolute, out var endpoint) ||
                (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
            {
                failures.Add($"{prefix}.endpoint must be an absolute http(s) URL.");
            }

            if (!AgentAuthModes.All.Contains(agent.Auth))
            {
                failures.Add(
                    $"{prefix}.auth '{agent.Auth}' is invalid. Allowed: {string.Join(", ", AgentAuthModes.All)}.");
            }

            if (string.Equals(agent.Auth, AgentAuthModes.ApiKey, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(agent.ApiKey))
            {
                failures.Add($"{prefix}.api_key is required when auth is api_key.");
            }

            if (agent.Writes && agent.Retries > 0)
                failures.Add($"{prefix}.retries must be 0 when writes is true (retries never applied to writes).");

            if (agent.AllowedRoles.Count == 0)
                failures.Add($"{prefix}.allowed_roles must contain at least one role or '*'.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
