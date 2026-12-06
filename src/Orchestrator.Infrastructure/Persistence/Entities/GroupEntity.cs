namespace Orchestrator.Infrastructure.Persistence.Entities;

public sealed class GroupEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Comma-separated orchestrator roles granted via this group.</summary>
    public string Roles { get; set; } = string.Empty;
    /// <summary>Comma-separated console features (see OrchestratorFeatures) granted to members.</summary>
    public string Features { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public ICollection<UserGroupEntity> Members { get; set; } = [];
}