namespace Orchestrator.Infrastructure.Persistence.Entities;

public sealed class UserGroupEntity
{
    public Guid UserId { get; set; }
    public AppUserEntity User { get; set; } = null!;

    public Guid GroupId { get; set; }
    public GroupEntity Group { get; set; } = null!;
}