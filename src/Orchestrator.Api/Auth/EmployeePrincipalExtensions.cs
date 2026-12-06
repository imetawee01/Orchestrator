using System.Security.Claims;
using Orchestrator.Core.Auth;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Auth;

public static class EmployeePrincipalExtensions
{
    public static EmployeePrincipal? ToEmployeePrincipal(this ClaimsPrincipal user, HttpContext httpContext)
    {
        if (user.Identity?.IsAuthenticated != true)
            return null;

        var config = httpContext.RequestServices.GetRequiredService<IConfigSnapshotProvider>();
        var auth = config.Current.Orchestrator.Auth;

        var employeeId = user.FindFirst(auth.EmployeeIdClaim)?.Value
                         ?? user.FindFirst("oid")?.Value;
        if (string.IsNullOrWhiteSpace(employeeId))
            return null;

        var displayName = user.FindFirst(auth.DisplayNameClaim)?.Value
                          ?? user.FindFirst("preferred_username")?.Value
                          ?? employeeId;

        var roles = user.FindAll(auth.RolesClaim)
            .Select(c => c.Value)
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Never forward integration API keys to downstream agents as a user token.
        var isApiKey = string.Equals(user.FindFirst("auth_method")?.Value, "api_key", StringComparison.OrdinalIgnoreCase)
                       || user.FindFirst(ApiKeyDefaults.ApiKeyIdClaim) is not null;
        var token = "";
        if (!isApiKey)
        {
            token = httpContext.Request.Headers.Authorization.ToString();
            if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                token = token["Bearer ".Length..].Trim();
        }

        return new EmployeePrincipal(employeeId, displayName, roles, token);
    }
}
