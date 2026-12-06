using Orchestrator.Api.Auth;
using Orchestrator.Core.Sessions;

namespace Orchestrator.Api.Endpoints;

public static class SessionEndpoints
{
    public static RouteGroupBuilder MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1").RequireAuthorization()
            .AddEndpointFilter(FeatureAccess.Filter)
            .RequiresFeature(Orchestrator.Core.Auth.OrchestratorFeatures.Chat);
        group.MapDelete("/session", DeleteSessionAsync);
        return group;
    }

    private static async Task<IResult> DeleteSessionAsync(
        HttpContext httpContext,
        ISessionStore sessionStore,
        IPendingActionStore pendingActionStore,
        CancellationToken cancellationToken)
    {
        var employee = httpContext.User.ToEmployeePrincipal(httpContext);
        if (employee is null)
            return Results.Unauthorized();

        var existing = await sessionStore.GetAsync(employee.EmployeeId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
            await pendingActionStore.ClearAsync(existing.SessionId, cancellationToken).ConfigureAwait(false);

        await sessionStore.DeleteAsync(employee.EmployeeId, cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }
}
