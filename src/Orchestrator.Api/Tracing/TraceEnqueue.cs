using Orchestrator.Core.Auth;
using Orchestrator.Core.Routing;
using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Tracing;

public static class TraceEnqueue
{
    public static void TryEnqueue(
        ITraceWriter writer,
        IConfigSnapshotProvider config,
        RoutingResult result,
        EmployeePrincipal employee)
    {
        var snap = config.Current;
        var routerModel = snap.Orchestrator.Routing.Model;
        if (snap.Orchestrator.Models.TryGetValue(routerModel, out var model))
            routerModel = model.Model;

        var storeMessage = snap.Orchestrator.Logging.StoreMessageText;
        var masked = storeMessage ? result.MessageMasked : null;
        var trace = TurnTraceFactory.FromRoutingResult(
            result with { MessageMasked = masked },
            employee,
            routerModel,
            snap.ConfigVersion,
            snap.PromptVersion);

        writer.TryEnqueue(trace);
    }
}
