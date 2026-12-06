using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Orchestrator.Api.Auth;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth");
        group.MapPost("/login", LoginAsync);
        group.MapGet("/me", Me).RequireAuthorization();
        group.MapPost("/logout", Logout).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest body,
        OrchestratorDbContext db,
        IPasswordHasher<AppUserEntity> hasher,
        LocalJwtIssuer jwt,
        UserRoleResolver roleResolver,
        IConfiguration configuration,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var username = body.Username?.Trim() ?? string.Empty;
        var password = body.Password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return Results.Json(new { error = "Username and password are required." }, statusCode: StatusCodes.Status400BadRequest);

        var key = username.ToLower();
        var user = await db.Users
            .FirstOrDefaultAsync(
                u => u.Username.ToLower() == key || u.EmployeeId.ToLower() == key,
                ct)
            .ConfigureAwait(false);

        if (user is null || !user.IsActive)
            return Results.Json(new { error = "Invalid username or password." }, statusCode: StatusCodes.Status401Unauthorized);

        var verify = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verify == PasswordVerificationResult.Failed)
            return Results.Json(new { error = "Invalid username or password." }, statusCode: StatusCodes.Status401Unauthorized);

        if (verify == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        var directRoles = UserRoleResolver.DirectRoles(user);
        var groups = await roleResolver.ResolveGroupsAsync(user.Id, ct).ConfigureAwait(false);
        var roles = await roleResolver.ResolveEffectiveRolesAsync(user.Id, ct).ConfigureAwait(false);
        var features = await roleResolver.ResolveEffectiveFeaturesAsync(
            user.Id, roles, config.Current.Orchestrator.Auth.AdminRole, ct).ConfigureAwait(false);
        var lifetimeHours = configuration.GetValue("Auth:TokenLifetimeHours", 12);
        if (lifetimeHours < 1) lifetimeHours = 1;
        if (lifetimeHours > 168) lifetimeHours = 168;

        var (token, expiresAt) = jwt.CreateToken(
            user.EmployeeId,
            user.DisplayName,
            roles,
            TimeSpan.FromHours(lifetimeHours));

        return Results.Ok(new
        {
            token,
            employee_id = user.EmployeeId,
            display_name = user.DisplayName,
            roles,
            features,
            direct_roles = directRoles,
            groups = groups.Select(g => new { g.Id, g.Name, g.Slug }),
            expires_at = expiresAt
        });
    }

    // Second parameter keeps minimal APIs from binding this as a raw RequestDelegate, which would drop the IResult.
    private static async Task<IResult> Me(HttpContext http, CancellationToken ct)
    {
        var employee = http.User.ToEmployeePrincipal(http);
        if (employee is null)
            return Results.Unauthorized();

        var features = await FeatureAccess.GetFeaturesAsync(http).ConfigureAwait(false);
        return Results.Ok(new
        {
            employee_id = employee.EmployeeId,
            display_name = employee.DisplayName,
            roles = employee.Roles,
            features
        });
    }

    private static IResult Logout() => Results.Ok(new { ok = true });

    private sealed record LoginRequest(string? Username, string? Password);
}
