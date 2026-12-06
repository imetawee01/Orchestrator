using System.Text;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Core.Routing;

/// <summary>
/// Builds the LLM tool description from agent registry fields using a fixed template.
/// Admins fill description / use_when / do_not_use_when; this class formats them.
/// </summary>
public static class ToolDescriptionBuilder
{
    public static string Build(AgentOptions agent)
    {
        ArgumentNullException.ThrowIfNull(agent);

        var sb = new StringBuilder();
        sb.Append(agent.Description.Trim());

        if (agent.UseWhen.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.Append("Use when: ");
            sb.Append(string.Join("; ", agent.UseWhen.Select(s => s.Trim()).Where(s => s.Length > 0)));
            sb.Append('.');
        }

        if (agent.DoNotUseWhen.Count > 0)
        {
            sb.AppendLine();
            sb.Append("Do not use when: ");
            sb.Append(string.Join("; ", agent.DoNotUseWhen.Select(s => s.Trim()).Where(s => s.Length > 0)));
            sb.Append('.');
        }

        return sb.ToString().Trim();
    }
}
