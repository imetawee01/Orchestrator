using Microsoft.EntityFrameworkCore;
using Orchestrator.Core.Auth;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Infrastructure.Auth;

public sealed class UserRoleResolver
{
    private readonly OrchestratorDbContext _db;

    public UserRoleResolver(OrchestratorDbContext db) => _db = db;

    public async Task<IReadOnlyList<string>> ResolveEffectiveRolesAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct)
            .ConfigureAwait(false);
        if (user is null || !user.IsActive)
            return [OrchestratorRoles.LegacyUser];

        var groupRoles = await (
            from ug in _db.UserGroups.AsNoTracking()
            join g in _db.Groups.AsNoTracking() on ug.GroupId equals g.Id
            where ug.UserId == userId && g.IsActive
            select g.Roles)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var direct = OrchestratorRoles.ParseList(user.Roles);
        var fromGroups = groupRoles.SelectMany(OrchestratorRoles.ParseList);
        return OrchestratorRoles.BuildTokenRoles(direct, fromGroups);
    }

    /// <summary>Union of features from the user's active groups; admin roles get every feature.</summary>
    public async Task<IReadOnlyList<string>> ResolveEffectiveFeaturesAsync(
        Guid userId,
        IReadOnlyList<string> effectiveRoles,
        string adminRole,
        CancellationToken ct = default)
    {
        if (OrchestratorRoles.HasAdminPrivilege(effectiveRoles, adminRole))
            return OrchestratorFeatures.Catalog.Select(f => f.Id).ToList();

        var groupFeatures = await (
            from ug in _db.UserGroups.AsNoTracking()
            join g in _db.Groups.AsNoTracking() on ug.GroupId equals g.Id
            where ug.UserId == userId && g.IsActive
            select g.Features)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return OrchestratorFeatures.Sanitize(groupFeatures.SelectMany(OrchestratorRoles.ParseList));
    }

    public async Task<IReadOnlyList<GroupSummary>> ResolveGroupsAsync(Guid userId, CancellationToken ct = default)
    {
        var rows = await (
            from ug in _db.UserGroups.AsNoTracking()
            join g in _db.Groups.AsNoTracking() on ug.GroupId equals g.Id
            where ug.UserId == userId
            orderby g.Name
            select new { g.Id, g.Name, g.Slug, g.IsActive, g.Roles, g.Features })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Select(g => new GroupSummary(
                g.Id, g.Name, g.Slug, g.IsActive,
                OrchestratorRoles.ParseList(g.Roles),
                OrchestratorFeatures.Sanitize(OrchestratorRoles.ParseList(g.Features))))
            .ToList();
    }

    public static IReadOnlyList<string> DirectRoles(AppUserEntity user) =>
        OrchestratorRoles.ParseList(user.Roles);

    public sealed record GroupSummary(
        Guid Id,
        string Name,
        string Slug,
        bool IsActive,
        IReadOnlyList<string> Roles,
        IReadOnlyList<string> Features);
}