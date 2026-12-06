using Orchestrator.Core.Auth;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Auth;

public static class AdminAuth
{
    public const string PolicyName = "AssistantAdmin";
    public const string RateLimitPolicy = "admin";

    public static bool IsAdmin(HttpContext httpContext)
    {
        var employee = httpContext.User.ToEmployeePrincipal(httpContext);
        if (employee is null)
            return false;

        var config = httpContext.RequestServices.GetRequiredService<IConfigSnapshotProvider>();
        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        return OrchestratorRoles.HasAdminPrivilege(employee.Roles, adminRole);
    }

    public static IResult? ForbidIfNotAdmin(HttpContext httpContext)
    {
        if (httpContext.User.Identity?.IsAuthenticated != true)
            return Results.Unauthorized();

        return IsAdmin(httpContext) ? null : Results.Forbid();
    }
}
