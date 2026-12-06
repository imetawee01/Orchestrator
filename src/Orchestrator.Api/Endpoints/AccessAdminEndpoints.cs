using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Orchestrator.Core.Auth;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Api.Endpoints;

public static class AccessAdminEndpoints
{
    public static RouteGroupBuilder MapAccessAdminRoutes(this RouteGroupBuilder group)
    {
        group.MapGet("/roles", GetRoles);
        group.MapGet("/features", GetFeatures);
        group.MapGet("/users", ListUsersAsync);
        group.MapPost("/users", CreateUserAsync);
        group.MapGet("/users/{id:guid}", GetUserAsync);
        group.MapPut("/users/{id:guid}", UpdateUserAsync);
        group.MapPost("/users/{id:guid}/reset-password", ResetPasswordAsync);
        group.MapDelete("/users/{id:guid}", DeactivateUserAsync);

        group.MapGet("/groups", ListGroupsAsync);
        group.MapPost("/groups", CreateGroupAsync);
        group.MapGet("/groups/{id:guid}", GetGroupAsync);
        group.MapPut("/groups/{id:guid}", UpdateGroupAsync);
        group.MapDelete("/groups/{id:guid}", DeleteGroupAsync);
        return group;
    }

    private static IResult GetRoles() =>
        Results.Ok(new
        {
            items = OrchestratorRoles.Catalog.Select(r => new
            {
                id = r.Id,
                title = r.Title,
                description = r.Description
            })
        });

    private static IResult GetFeatures() =>
        Results.Ok(new
        {
            items = OrchestratorFeatures.Catalog.Select(f => new
            {
                id = f.Id,
                title = f.Title,
                description = f.Description
            })
        });

    private static async Task<IResult> ListUsersAsync(
        OrchestratorDbContext db,
        UserRoleResolver roles,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var users = await db.Users
            .OrderBy(u => u.Username)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        var items = new List<object>();
        foreach (var user in users)
            items.Add(await ToUserDtoAsync(user, roles, adminRole, ct).ConfigureAwait(false));

        return Results.Ok(new { items });
    }

    private static async Task<IResult> GetUserAsync(
        Guid id,
        OrchestratorDbContext db,
        UserRoleResolver roles,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
        if (user is null)
            return Results.NotFound(new { error = "User not found." });

        return Results.Ok(await ToUserDtoAsync(user, roles, config.Current.Orchestrator.Auth.AdminRole, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CreateUserAsync(
        CreateUserRequest body,
        OrchestratorDbContext db,
        IPasswordHasher<AppUserEntity> hasher,
        UserRoleResolver roles,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var username = body.Username?.Trim() ?? string.Empty;
        var password = body.Password ?? string.Empty;
        var displayName = body.DisplayName?.Trim() ?? string.Empty;
        var employeeId = body.EmployeeId?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return Results.BadRequest(new { error = "Username and password are required." });
        if (password.Length < 8)
            return Results.BadRequest(new { error = "Password must be at least 8 characters." });
        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(employeeId))
            return Results.BadRequest(new { error = "Display name and employee id (email) are required." });

        var directRoles = SanitizeRoles(body.DirectRoles);
        if (directRoles.Count == 0)
            directRoles = [OrchestratorRoles.User];

        if (await db.Users.AnyAsync(u => u.Username.ToLower() == username.ToLower(), ct).ConfigureAwait(false))
            return Results.BadRequest(new { error = "Username already exists." });

        var groupIds = await ResolveGroupIdsAsync(db, body.GroupIds, ct).ConfigureAwait(false);
        if (groupIds is null)
            return Results.BadRequest(new { error = "One or more groups were not found." });

        var user = new AppUserEntity
        {
            Id = Guid.NewGuid(),
            Username = username,
            DisplayName = displayName,
            EmployeeId = employeeId,
            Roles = OrchestratorRoles.Join(directRoles),
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        user.PasswordHash = hasher.HashPassword(user, password);

        db.Users.Add(user);
        foreach (var groupId in groupIds)
            db.UserGroups.Add(new UserGroupEntity { UserId = user.Id, GroupId = groupId });

        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        var dto = await ToUserDtoAsync(user, roles, config.Current.Orchestrator.Auth.AdminRole, ct).ConfigureAwait(false);
        return Results.Created($"/admin/users/{user.Id}", dto);
    }

    private static async Task<IResult> UpdateUserAsync(
        Guid id,
        UpdateUserRequest body,
        OrchestratorDbContext db,
        UserRoleResolver roles,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
        if (user is null)
            return Results.NotFound(new { error = "User not found." });

        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        var directRoles = SanitizeRoles(body.DirectRoles);
        var groupIds = body.GroupIds is null
            ? null
            : await ResolveGroupIdsAsync(db, body.GroupIds, ct).ConfigureAwait(false);

        if (groupIds is null && body.GroupIds is not null)
            return Results.BadRequest(new { error = "One or more groups were not found." });

        var prospectiveDirect = directRoles.Count > 0 ? directRoles : UserRoleResolver.DirectRoles(user);
        if (body.IsActive == false || (directRoles.Count > 0 && !OrchestratorRoles.HasAdminPrivilege(prospectiveDirect, adminRole)))
        {
            if (await WouldRemoveLastAdminAsync(db, roles, adminRole, user.Id, prospectiveDirect, groupIds, body.IsActive, ct)
                .ConfigureAwait(false))
            {
                return Results.BadRequest(new { error = "Cannot remove the last platform administrator." });
            }
        }

        if (!string.IsNullOrWhiteSpace(body.DisplayName))
            user.DisplayName = body.DisplayName.Trim();
        if (!string.IsNullOrWhiteSpace(body.EmployeeId))
            user.EmployeeId = body.EmployeeId.Trim();
        if (directRoles.Count > 0)
            user.Roles = OrchestratorRoles.Join(directRoles);
        if (body.IsActive.HasValue)
            user.IsActive = body.IsActive.Value;

        if (groupIds is not null)
        {
            var existing = await db.UserGroups.Where(ug => ug.UserId == id).ToListAsync(ct).ConfigureAwait(false);
            db.UserGroups.RemoveRange(existing);
            foreach (var groupId in groupIds)
                db.UserGroups.Add(new UserGroupEntity { UserId = id, GroupId = groupId });
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        return Results.Ok(await ToUserDtoAsync(user, roles, adminRole, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> ResetPasswordAsync(
        Guid id,
        ResetPasswordRequest body,
        OrchestratorDbContext db,
        IPasswordHasher<AppUserEntity> hasher,
        CancellationToken ct)
    {
        var password = body.Password ?? string.Empty;
        if (string.IsNullOrEmpty(password))
            return Results.BadRequest(new { error = "Password is required." });
        if (password.Length < 8)
            return Results.BadRequest(new { error = "Password must be at least 8 characters." });

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
        if (user is null)
            return Results.NotFound(new { error = "User not found." });

        user.PasswordHash = hasher.HashPassword(user, password);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { id = user.Id, note = "Password updated." });
    }

    private static async Task<IResult> DeactivateUserAsync(
        Guid id,
        OrchestratorDbContext db,
        UserRoleResolver roles,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
        if (user is null)
            return Results.NotFound(new { error = "User not found." });

        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        if (await WouldRemoveLastAdminAsync(db, roles, adminRole, user.Id, UserRoleResolver.DirectRoles(user), null, false, ct)
            .ConfigureAwait(false))
            return Results.BadRequest(new { error = "Cannot deactivate the last platform administrator." });

        user.IsActive = false;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { id = user.Id, is_active = false });
    }

    private static async Task<IResult> ListGroupsAsync(OrchestratorDbContext db, CancellationToken ct)
    {
        var groups = await db.Groups
            .Include(g => g.Members)
            .OrderBy(g => g.Name)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return Results.Ok(new { items = groups.Select(ToGroupDto) });
    }

    private static async Task<IResult> GetGroupAsync(Guid id, OrchestratorDbContext db, CancellationToken ct)
    {
        var group = await db.Groups
            .Include(g => g.Members)
            .FirstOrDefaultAsync(g => g.Id == id, ct)
            .ConfigureAwait(false);
        if (group is null)
            return Results.NotFound(new { error = "Group not found." });

        return Results.Ok(ToGroupDto(group));
    }

    private static async Task<IResult> CreateGroupAsync(CreateGroupRequest body, OrchestratorDbContext db, CancellationToken ct)
    {
        var name = body.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            return Results.BadRequest(new { error = "Name is required." });

        var roles = SanitizeRoles(body.Roles);
        if (roles.Count == 0)
            roles = [OrchestratorRoles.User];
        var features = OrchestratorFeatures.Sanitize(body.Features);

        var slug = string.IsNullOrWhiteSpace(body.Slug)
            ? OrchestratorRoles.Slugify(name)
            : OrchestratorRoles.Slugify(body.Slug!);

        if (await db.Groups.AnyAsync(g => g.Slug == slug, ct).ConfigureAwait(false))
            return Results.BadRequest(new { error = "Slug already exists." });

        var group = new GroupEntity
        {
            Id = Guid.NewGuid(),
            Name = name,
            Slug = slug,
            Description = body.Description?.Trim(),
            Roles = OrchestratorRoles.Join(roles),
            Features = string.Join(',', features),
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        db.Groups.Add(group);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Created($"/admin/groups/{group.Id}", ToGroupDto(group));
    }

    private static async Task<IResult> UpdateGroupAsync(
        Guid id,
        UpdateGroupRequest body,
        OrchestratorDbContext db,
        UserRoleResolver roleResolver,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var group = await db.Groups.Include(g => g.Members).FirstOrDefaultAsync(g => g.Id == id, ct).ConfigureAwait(false);
        if (group is null)
            return Results.NotFound(new { error = "Group not found." });

        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        var roleList = SanitizeRoles(body.Roles);
        if (roleList.Count == 0 && body.Roles is not null)
            roleList = [OrchestratorRoles.User];

        if (body.IsActive == false
            || (roleList.Count > 0 && !roleList.Any(r => OrchestratorRoles.IsAdminRole(r, adminRole))))
        {
            if (await WouldRemoveLastAdminViaGroupAsync(db, roleList, adminRole, group, body.IsActive, ct).ConfigureAwait(false))
                return Results.BadRequest(new { error = "Cannot remove admin access from the last administrator group." });
        }

        if (!string.IsNullOrWhiteSpace(body.Name))
            group.Name = body.Name.Trim();
        if (!string.IsNullOrWhiteSpace(body.Description))
            group.Description = body.Description.Trim();
        if (roleList.Count > 0)
            group.Roles = OrchestratorRoles.Join(roleList);
        if (body.Features is not null)
            group.Features = string.Join(',', OrchestratorFeatures.Sanitize(body.Features));
        if (body.IsActive.HasValue)
            group.IsActive = body.IsActive.Value;

        if (!string.IsNullOrWhiteSpace(body.Slug))
        {
            var slug = OrchestratorRoles.Slugify(body.Slug!);
            if (!string.Equals(slug, group.Slug, StringComparison.Ordinal)
                && await db.Groups.AnyAsync(g => g.Slug == slug && g.Id != id, ct).ConfigureAwait(false))
                return Results.BadRequest(new { error = "Slug already exists." });
            group.Slug = slug;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(ToGroupDto(group));
    }

    private static async Task<IResult> DeleteGroupAsync(
        Guid id,
        OrchestratorDbContext db,
        UserRoleResolver roleResolver,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var group = await db.Groups.Include(g => g.Members).FirstOrDefaultAsync(g => g.Id == id, ct).ConfigureAwait(false);
        if (group is null)
            return Results.NotFound(new { error = "Group not found." });

        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        if (await WouldRemoveLastAdminViaGroupAsync(db, OrchestratorRoles.ParseList(group.Roles), adminRole, group, false, ct)
            .ConfigureAwait(false))
            return Results.BadRequest(new { error = "Cannot delete the last administrator group with members." });

        db.Groups.Remove(group);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static List<string> SanitizeRoles(string[]? roles)
    {
        if (roles is null || roles.Length == 0)
            return [];
        return roles
            .Where(r => !string.IsNullOrWhiteSpace(r) && OrchestratorRoles.AssignableRoleIds.Contains(r.Trim()))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<List<Guid>?> ResolveGroupIdsAsync(OrchestratorDbContext db, Guid[]? ids, CancellationToken ct)
    {
        if (ids is null || ids.Length == 0)
            return [];
        var distinct = ids.Distinct().ToArray();
        var found = await db.Groups.Where(g => distinct.Contains(g.Id) && g.IsActive)
            .Select(g => g.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return found.Count == distinct.Length ? found : null;
    }

    private static async Task<bool> WouldRemoveLastAdminAsync(
        OrchestratorDbContext db,
        UserRoleResolver roles,
        string adminRole,
        Guid userId,
        IReadOnlyList<string> prospectiveDirect,
        List<Guid>? prospectiveGroupIds,
        bool? isActive,
        CancellationToken ct)
    {
        var activeAdmins = await CountActiveAdminsAsync(db, roles, adminRole, ct).ConfigureAwait(false);
        if (activeAdmins > 1)
            return false;

        var currentEffective = await roles.ResolveEffectiveRolesAsync(userId, ct).ConfigureAwait(false);
        if (!OrchestratorRoles.HasAdminPrivilege(currentEffective, adminRole))
            return false;

        if (isActive == false)
            return true;

        var groups = prospectiveGroupIds ?? await db.UserGroups.Where(ug => ug.UserId == userId)
            .Select(ug => ug.GroupId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var groupRoles = await db.Groups.Where(g => groups.Contains(g.Id) && g.IsActive)
            .Select(g => g.Roles)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var effective = OrchestratorRoles.BuildTokenRoles(prospectiveDirect, groupRoles.SelectMany(OrchestratorRoles.ParseList));
        return !OrchestratorRoles.HasAdminPrivilege(effective, adminRole);
    }

    private static async Task<bool> WouldRemoveLastAdminViaGroupAsync(
        OrchestratorDbContext db,
        IReadOnlyList<string> prospectiveGroupRoles,
        string adminRole,
        GroupEntity group,
        bool? isActive,
        CancellationToken ct)
    {
        if (!OrchestratorRoles.HasAdminPrivilege(OrchestratorRoles.ParseList(group.Roles), adminRole))
            return false;

        var activeAdmins = await CountActiveAdminsAsync(db, new UserRoleResolver(db), adminRole, ct).ConfigureAwait(false);
        if (activeAdmins > 1)
            return false;

        if (isActive == false || !group.Members.Any())
            return group.Members.Any(m => true);

        if (!OrchestratorRoles.HasAdminPrivilege(prospectiveGroupRoles, adminRole))
            return true;

        return false;
    }

    private static async Task<int> CountActiveAdminsAsync(
        OrchestratorDbContext db,
        UserRoleResolver roles,
        string adminRole,
        CancellationToken ct)
    {
        var users = await db.Users.Where(u => u.IsActive).Select(u => u.Id).ToListAsync(ct).ConfigureAwait(false);
        var count = 0;
        foreach (var id in users)
        {
            var effective = await roles.ResolveEffectiveRolesAsync(id, ct).ConfigureAwait(false);
            if (OrchestratorRoles.HasAdminPrivilege(effective, adminRole))
                count++;
        }
        return count;
    }

    private static async Task<object> ToUserDtoAsync(
        AppUserEntity user,
        UserRoleResolver roles,
        string adminRole,
        CancellationToken ct)
    {
        var effective = await roles.ResolveEffectiveRolesAsync(user.Id, ct).ConfigureAwait(false);
        var groups = await roles.ResolveGroupsAsync(user.Id, ct).ConfigureAwait(false);
        var features = await roles.ResolveEffectiveFeaturesAsync(user.Id, effective, adminRole, ct).ConfigureAwait(false);
        return new
        {
            id = user.Id,
            username = user.Username,
            display_name = user.DisplayName,
            employee_id = user.EmployeeId,
            is_active = user.IsActive,
            is_admin = OrchestratorRoles.HasAdminPrivilege(effective, adminRole),
            direct_roles = UserRoleResolver.DirectRoles(user),
            effective_roles = effective,
            effective_features = features,
            group_ids = groups.Select(g => g.Id).ToArray(),
            groups = groups.Select(g => new { id = g.Id, name = g.Name, slug = g.Slug, is_active = g.IsActive, roles = g.Roles, features = g.Features }),
            created_at = user.CreatedAtUtc
        };
    }

    private static object ToGroupDto(GroupEntity group) => new
    {
        id = group.Id,
        name = group.Name,
        slug = group.Slug,
        description = group.Description,
        roles = group.Roles,
        direct_roles = OrchestratorRoles.ParseList(group.Roles),
        features = OrchestratorFeatures.Sanitize(OrchestratorRoles.ParseList(group.Features)),
        is_active = group.IsActive,
        member_count = group.Members.Count,
        created_at = group.CreatedAtUtc
    };

    private sealed record CreateUserRequest(
        string? Username,
        string? Password,
        string? DisplayName,
        string? EmployeeId,
        string[]? DirectRoles,
        Guid[]? GroupIds);

    private sealed record UpdateUserRequest(
        string? DisplayName,
        string? EmployeeId,
        string[]? DirectRoles,
        Guid[]? GroupIds,
        bool? IsActive);

    private sealed record ResetPasswordRequest(string? Password);

    private sealed record CreateGroupRequest(
        string? Name,
        string? Slug,
        string? Description,
        string[]? Roles,
        string[]? Features);

    private sealed record UpdateGroupRequest(
        string? Name,
        string? Slug,
        string? Description,
        string[]? Roles,
        string[]? Features,
        bool? IsActive);
}