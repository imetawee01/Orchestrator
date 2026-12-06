using Orchestrator.Api.Auth;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Endpoints;

public static class DevAuthEndpoints
{
    public static IEndpointRouteBuilder MapDevAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/dev");
        group.MapGet("/session", GetSession);
        group.MapPost("/token", MintToken);
        return app;
    }

    private static IResult GetSession(LocalJwtIssuer jwt, IConfigSnapshotProvider config)
    {
        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        var (token, expiresAt) = jwt.CreateToken(
            "local-admin",
            "Local Admin",
            ["employee", adminRole]);

        return Results.Ok(new
        {
            token,
            employee_id = "local-admin",
            display_name = "Local Admin",
            roles = new[] { "employee", adminRole },
            expires_at = expiresAt,
            note = "Development-only session. Prefer /auth/login for normal use."
        });
    }

    private static IResult MintToken(TokenRequest body, LocalJwtIssuer jwt, IConfigSnapshotProvider config)
    {
        var roles = body.Roles is { Length: > 0 }
            ? body.Roles
            : ["employee"];

        if (body.Admin == true)
        {
            var adminRole = config.Current.Orchestrator.Auth.AdminRole;
            roles = roles.Append(adminRole).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        var (token, expiresAt) = jwt.CreateToken(
            string.IsNullOrWhiteSpace(body.EmployeeId) ? "local-user" : body.EmployeeId,
            string.IsNullOrWhiteSpace(body.DisplayName) ? "Local User" : body.DisplayName,
            roles);

        return Results.Ok(new { token, roles, expires_at = expiresAt });
    }

    private sealed record TokenRequest(string? EmployeeId, string? DisplayName, string[]? Roles, bool? Admin);
}
