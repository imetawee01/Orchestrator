using Orchestrator.Core.Auth;
using Orchestrator.Core.Routing;

namespace Orchestrator.Core.Tracing;

public static class TurnTraceFactory
{
    public static TurnTrace FromRoutingResult(
        RoutingResult result,
        EmployeePrincipal employee,
        string? routerModel,
        int configVersion,
        int promptVersion) =>
        new(
            result.TurnId,
            result.SessionId,
            employee.EmployeeId,
            employee.Roles,
            result.MessageMasked,
            result.Answer,
            result.Outcome,
            result.IsConfirmation,
            result.Hops,
            (int)result.LatencyMs,
            result.PromptTokens,
            result.CompletionTokens,
            routerModel,
            configVersion,
            promptVersion,
            result.ToolCalls);
}
