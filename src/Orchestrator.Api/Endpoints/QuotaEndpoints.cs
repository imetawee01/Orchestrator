using Orchestrator.Api.Auth;
using Orchestrator.Core.Quotas;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Endpoints;

public static class QuotaEndpoints
{
    public static RouteGroupBuilder MapQuotaEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1").RequireAuthorization()
            .AddEndpointFilter(FeatureAccess.Filter)
            .RequiresFeature(Orchestrator.Core.Auth.OrchestratorFeatures.Chat);

        group.MapGet("/quota", GetQuotaAsync);
        return group;
    }

    private static async Task<IResult> GetQuotaAsync(
        HttpContext httpContext,
        IQuotaStore quotaStore,
        IConfigSnapshotProvider config,
        CancellationToken cancellationToken)
    {
        var employee = httpContext.User.ToEmployeePrincipal(httpContext);
        if (employee is null)
            return Results.Unauthorized();

        var snap = config.Current;
        var decision = QuotaResolver.Resolve(
            snap.Quotas,
            employee.EmployeeId,
            employee.Roles,
            DateTimeOffset.UtcNow);

        if (decision.IsExempt)
        {
            return Results.Ok(new
            {
                limit = decision.Limit,
                used = 0,
                remaining = decision.Limit,
                exempt = true,
                resets_at_timezone = snap.Quotas.Timezone,
                date = decision.DateKey
            });
        }

        var used = await quotaStore.GetUsedAsync(employee.EmployeeId, decision.DateKey, cancellationToken)
            .ConfigureAwait(false);
        var remaining = Math.Max(0, decision.Limit - used);

        return Results.Ok(new
        {
            limit = decision.Limit,
            used,
            remaining,
            exempt = false,
            resets_at_timezone = snap.Quotas.Timezone,
            date = decision.DateKey
        });
    }
}
