using System.Globalization;
using System.Text.RegularExpressions;

namespace Orchestrator.Core.Routing;

/// <summary>
/// Fills placeholders in the orchestrator system prompt.
/// Supported: {{assistant_name}}, {{assistant_description}}, {{today}},
/// {{employee_display_name}}, {{employee_roles}}, {{remaining_quota}}, {{out_of_scope_reply}}.
/// </summary>
public static partial class PromptRenderer
{
    [GeneratedRegex(@"\{\{(?<key>[a-z_]+)\}\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);

        return PlaceholderRegex().Replace(template, match =>
        {
            var key = match.Groups["key"].Value;
            foreach (var (k, v) in values)
            {
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    return v;
            }

            return match.Value;
        });
    }

    public static IReadOnlyDictionary<string, string> BuildValues(
        string assistantName,
        string assistantDescription,
        DateOnly today,
        string employeeDisplayName,
        IEnumerable<string> employeeRoles,
        int remainingQuota,
        string outOfScopeReply)
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["assistant_name"] = assistantName,
            ["assistant_description"] = assistantDescription,
            ["today"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["employee_display_name"] = employeeDisplayName,
            ["employee_roles"] = string.Join(", ", employeeRoles),
            ["remaining_quota"] = remainingQuota.ToString(),
            ["out_of_scope_reply"] = outOfScopeReply
        };
    }
}
