using Orchestrator.Core.Configuration;

namespace Orchestrator.Core.Policy;

public static class RoleFilter
{
    public static IReadOnlyList<AgentOptions> FilterEnabledForRoles(
        IEnumerable<AgentOptions> agents,
        IEnumerable<string> employeeRoles)
    {
        var roles = employeeRoles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return agents
            .Where(a => a.Enabled)
            .Where(a => IsAllowed(a, roles))
            .ToList();
    }

    public static bool IsAllowed(AgentOptions agent, IReadOnlySet<string> employeeRoles)
    {
        if (agent.AllowedRoles.Any(r => r == "*"))
            return true;

        return agent.AllowedRoles.Any(r => employeeRoles.Contains(r));
    }
}
