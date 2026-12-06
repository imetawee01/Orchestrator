using Microsoft.EntityFrameworkCore;
using Orchestrator.Core.Auth;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Persistence;

namespace Orchestrator.Api.Auth;

/// <summary>Endpoint metadata: caller needs at least one of these features.</summary>
public sealed record RequireFeatureMetadata(IReadOnlyList<string> AnyOf);

public static class FeatureAccess
{
    private const string CacheKey = "orch.features";

    public static TBuilder RequiresFeature<TBuilder>(this TBuilder builder, params string[] anyOf)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new RequireFeatureMetadata(anyOf));

    public static async Task<IReadOnlyList<string>> GetFeaturesAsync(HttpContext http)
    {
        if (http.Items.TryGetValue(CacheKey, out var cached) && cached is IReadOnlyList<string> hit)
            return hit;

        var features = await ResolveAsync(http).ConfigureAwait(false);
        http.Items[CacheKey] = features;
        return features;
    }

    private static async Task<IReadOnlyList<string>> ResolveAsync(HttpContext http)
    {
        var employee = http.User.ToEmployeePrincipal(http);
        if (employee is null)
            return [];

        var adminRole = http.RequestServices.GetRequiredService<IConfigSnapshotProvider>()
            .Current.Orchestrator.Auth.AdminRole;
        if (OrchestratorRoles.HasAdminPrivilege(employee.Roles, adminRole))
            return OrchestratorFeatures.Catalog.Select(f => f.Id).ToList();

        // Integration keys act on behalf of X-User-Email; they are not console users.
        var isApiKey = http.User.FindFirst(ApiKeyDefaults.ApiKeyIdClaim) is not null;
        if (isApiKey)
            return [OrchestratorFeatures.Chat];

        var db = http.RequestServices.GetRequiredService<OrchestratorDbContext>();
        var key = employee.EmployeeId.ToLower();
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.IsActive && (u.EmployeeId.ToLower() == key || u.Username.ToLower() == key))
            .ConfigureAwait(false);

        // Identity-provider users without a local account keep chat-only access.
        if (user is null)
            return [OrchestratorFeatures.Chat, OrchestratorFeatures.Logs];

        var resolver = http.RequestServices.GetRequiredService<UserRoleResolver>();
        var roles = await resolver.ResolveEffectiveRolesAsync(user.Id).ConfigureAwait(false);
        return await resolver.ResolveEffectiveFeaturesAsync(user.Id, roles, adminRole).ConfigureAwait(false);
    }

    /// <summary>Allows the call when the caller holds a required feature; endpoints without metadata stay admin-only.</summary>
    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (http.User.Identity?.IsAuthenticated != true)
            return Results.Unauthorized();

        var required = http.GetEndpoint()?.Metadata.GetOrderedMetadata<RequireFeatureMetadata>().LastOrDefault();
        if (required is null)
        {
            if (!AdminAuth.IsAdmin(http))
                return Results.Json(new { error = "Administrator access required." }, statusCode: StatusCodes.Status403Forbidden);
            return await next(context).ConfigureAwait(false);
        }

        var features = await GetFeaturesAsync(http).ConfigureAwait(false);
        if (!required.AnyOf.Any(f => features.Contains(f, StringComparer.OrdinalIgnoreCase)))
        {
            var names = string.Join(" or ", required.AnyOf.Select(OrchestratorFeatures.Title));
            return Results.Json(
                new { error = $"Your account does not have access to {names}. Ask an administrator to add it to one of your groups." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context).ConfigureAwait(false);
    }
}
