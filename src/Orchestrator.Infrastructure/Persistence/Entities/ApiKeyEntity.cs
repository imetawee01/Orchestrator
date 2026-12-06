namespace Orchestrator.Infrastructure.Persistence.Entities;

public sealed class ApiKeyEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KeyPrefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    /// <summary>Comma-separated roles, e.g. employee,assistant_admin.</summary>
    public string Roles { get; set; } = "employee,assistant_admin";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset? LastUsedAtUtc { get; set; }
}
