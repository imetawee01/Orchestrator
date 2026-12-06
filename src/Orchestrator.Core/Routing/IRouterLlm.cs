namespace Orchestrator.Core.Routing;

public sealed record RouterToolCall(
    string Id,
    string Name,
    string ArgumentsJson);

public sealed record RouterLlmResult(
    string? Text,
    IReadOnlyList<RouterToolCall> ToolCalls,
    int? PromptTokens,
    int? CompletionTokens);

public interface IRouterLlm
{
    Task<RouterLlmResult> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<AgentToolSchema> tools,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken cancellationToken = default);
}
