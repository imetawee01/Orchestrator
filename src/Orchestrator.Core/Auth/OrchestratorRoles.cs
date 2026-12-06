namespace Orchestrator.Core.Auth;

/// <summary>Console and integration role catalog (distinct from agent <c>allowed_roles</c> in agents.yaml).</summary>
public static class OrchestratorRoles
{
    public const string User = "orchestrator.user";
    public const string Admin = "orchestrator.admin";
    public const string Integrator = "orchestrator.integrator";

    public const string LegacyUser = "employee";
    public const string LegacyAdmin = "assistant_admin";

    public sealed record RoleDefinition(string Id, string Title, string Description);

    public static IReadOnlyList<RoleDefinition> Catalog { get; } =
    [
        new(User, "Console user", "Sign in, chat, quota, and feedback in the Employee Assistant."),
        new(Admin, "Platform administrator", "Full admin console, configuration, API keys, users and groups."),
        new(Integrator, "API integrator", "Issue and manage integration API keys (use with Admin or legacy admin)."),
        new(LegacyUser, "Employee (legacy)", "Backward-compatible alias for orchestrator.user."),
        new(LegacyAdmin, "Assistant admin (legacy)", "Backward-compatible alias for orchestrator.admin."),
    ];

    public static IReadOnlySet<string> AssignableRoleIds { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        User, Admin, Integrator, LegacyUser, LegacyAdmin
    };

    public static bool IsAdminRole(string role, string configuredAdminRole)
    {
        if (string.IsNullOrWhiteSpace(role))
            return false;
        if (string.Equals(role, Admin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, LegacyAdmin, StringComparison.OrdinalIgnoreCase))
            return true;
        return !string.IsNullOrWhiteSpace(configuredAdminRole)
               && string.Equals(role, configuredAdminRole, StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasAdminPrivilege(IEnumerable<string> roles, string configuredAdminRole) =>
        roles.Any(r => IsAdminRole(r, configuredAdminRole));

    public static IReadOnlyList<string> ParseList(string? csv) =>
        (csv ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static string Join(IEnumerable<string> roles) =>
        string.Join(',', roles.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>Combine direct + group roles, validate assignable ids, emit token roles including legacy aliases.</summary>
    public static IReadOnlyList<string> BuildTokenRoles(
        IEnumerable<string> directRoles,
        IEnumerable<string> groupRoles)
    {
        var merged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in directRoles.Concat(groupRoles))
        {
            if (string.IsNullOrWhiteSpace(role))
                continue;
            if (!AssignableRoleIds.Contains(role))
                continue;
            merged.Add(role.Trim());
        }

        if (merged.Count == 0)
            merged.Add(LegacyUser);

        if (merged.Contains(User) || merged.Contains(LegacyUser))
        {
            merged.Add(User);
            merged.Add(LegacyUser);
        }

        if (merged.Contains(Admin) || merged.Contains(LegacyAdmin))
        {
            merged.Add(Admin);
            merged.Add(LegacyAdmin);
        }

        return merged.OrderBy(r => r, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Slugify(string name)
    {
        var s = (name ?? string.Empty).Trim().ToLowerInvariant();
        if (s.Length == 0)
            return "group";
        var chars = s.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var slug = new string(chars);
        while (slug.Contains("--", StringComparison.Ordinal))
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Trim('-');
    }
}