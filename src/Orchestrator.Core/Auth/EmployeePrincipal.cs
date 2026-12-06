namespace Orchestrator.Core.Auth;

public sealed record EmployeePrincipal(
    string EmployeeId,
    string DisplayName,
    IReadOnlyList<string> Roles,
    string RawAccessToken)
{
    public bool HasRole(string role) =>
        Roles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase));
}
