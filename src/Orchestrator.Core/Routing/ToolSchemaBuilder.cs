using System.Text.Json;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Core.Routing;

public sealed record ToolParameterSchema(
    string Name,
    string Type,
    string Description,
    bool Required);

public sealed record AgentToolSchema(
    string Name,
    string Description,
    IReadOnlyList<ToolParameterSchema> Parameters);

public static class ToolSchemaBuilder
{
    public static IReadOnlyList<AgentToolSchema> Build(IEnumerable<AgentOptions> agents) =>
        agents.Select(BuildOne).ToList();

    public static AgentToolSchema BuildOne(AgentOptions agent)
    {
        var parameters = new List<ToolParameterSchema>
        {
            new("request", "string", "The employee's full request with relevant conversation details.", true)
        };

        if (agent.Writes)
        {
            parameters.Add(new(
                "confirmed_action_id",
                "string",
                "Only set when the employee confirmed this agent's pending draft action_id.",
                false));
        }

        foreach (var (name, _) in agent.ExtraParameters)
        {
            if (string.Equals(name, "request", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "confirmed_action_id", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            parameters.Add(new(name, "string", $"Extra parameter '{name}'.", false));
        }

        return new AgentToolSchema(agent.Name, ToolDescriptionBuilder.Build(agent), parameters);
    }

    public static string ToOpenAiToolsJson(IEnumerable<AgentToolSchema> tools)
    {
        var payload = tools.Select(t => new Dictionary<string, object?>
        {
            ["type"] = "function",
            ["function"] = new Dictionary<string, object?>
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["parameters"] = new Dictionary<string, object?>
                {
                    ["type"] = "object",
                    ["properties"] = t.Parameters.ToDictionary(
                        p => p.Name,
                        p => (object)new Dictionary<string, object?>
                        {
                            ["type"] = p.Type,
                            ["description"] = p.Description
                        }),
                    ["required"] = t.Parameters.Where(p => p.Required).Select(p => p.Name).ToArray()
                }
            }
        });

        return JsonSerializer.Serialize(payload);
    }
}
