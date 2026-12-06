using Microsoft.EntityFrameworkCore;
using Orchestrator.Api.Auth;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Api.Endpoints;

public static class ApiKeyEndpoints
{
    public static RouteGroupBuilder MapApiKeyAdminRoutes(this RouteGroupBuilder group)
    {
        group.MapGet("/api-keys", ListAsync);
        group.MapPost("/api-keys", CreateAsync);
        group.MapDelete("/api-keys/{id:guid}", RevokeAsync);
        group.MapGet("/api-docs", GetDocs);
        return group;
    }

    private static async Task<IResult> ListAsync(OrchestratorDbContext db, CancellationToken ct)
    {
        var keys = await db.ApiKeys
            .OrderByDescending(k => k.CreatedAtUtc)
            .Select(k => new
            {
                id = k.Id,
                name = k.Name,
                key_prefix = k.KeyPrefix,
                roles = k.Roles,
                is_active = k.IsActive,
                created_at = k.CreatedAtUtc,
                created_by = k.CreatedBy,
                last_used_at = k.LastUsedAtUtc
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return Results.Ok(new { items = keys });
    }

    private static async Task<IResult> CreateAsync(
        CreateApiKeyRequest body,
        HttpContext http,
        OrchestratorDbContext db,
        IConfigSnapshotProvider config,
        CancellationToken ct)
    {
        var name = body.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            return Results.BadRequest(new { error = "name is required." });

        var adminRole = config.Current.Orchestrator.Auth.AdminRole;
        if (string.IsNullOrWhiteSpace(adminRole))
            adminRole = "assistant_admin";

        var roles = body.Roles is { Length: > 0 }
            ? body.Roles
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : ["employee", adminRole];

        if (!roles.Any(r => string.Equals(r, "employee", StringComparison.OrdinalIgnoreCase)))
            roles = roles.Append("employee").ToArray();

        var employee = http.User.ToEmployeePrincipal(http);
        var raw = ApiKeyHasher.CreateRawKey();
        var entity = new ApiKeyEntity
        {
            Id = Guid.NewGuid(),
            Name = name,
            KeyPrefix = ApiKeyHasher.PublicPrefix(raw),
            KeyHash = ApiKeyHasher.Hash(raw),
            Roles = string.Join(',', roles),
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            CreatedBy = employee?.EmployeeId ?? "unknown"
        };

        db.ApiKeys.Add(entity);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        return Results.Ok(new
        {
            id = entity.Id,
            name = entity.Name,
            key_prefix = entity.KeyPrefix,
            roles,
            token = raw,
            note = "Store this token now. It will not be shown again.",
            required_headers = new
            {
                authorization = "Bearer <token>",
                user_email = ApiKeyDefaults.UserEmailHeader
            }
        });
    }

    private static async Task<IResult> RevokeAsync(
        Guid id,
        OrchestratorDbContext db,
        CancellationToken ct)
    {
        var key = await db.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, ct).ConfigureAwait(false);
        if (key is null)
            return Results.NotFound(new { error = "API key not found." });

        if (!key.IsActive)
            return Results.Ok(new { id = key.Id, is_active = false, note = "Already revoked." });

        key.IsActive = false;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { id = key.Id, is_active = false });
    }

    private static IResult GetDocs() =>
        Results.Ok(new
        {
            auth = new
            {
                type = "api_key",
                authorization = "Bearer orch_live_…",
                user_email_header = ApiKeyDefaults.UserEmailHeader,
                notes = new[]
                {
                    "Send the integration API key as Authorization: Bearer <api_key>.",
                    $"Send the end-user email on every request via {ApiKeyDefaults.UserEmailHeader}.",
                    "The email becomes the requester identity for sessions, quotas, feedback, and admin audit."
                }
            },
            placeholders = new
            {
                BASE_URL = "https://your-orchestrator-host",
                API_KEY = "orch_live_…",
                USER_EMAIL = "user@company.com"
            },
            items = ApiDocsCatalog.Build()
        });

    private sealed record CreateApiKeyRequest(string? Name, string[]? Roles);
}
