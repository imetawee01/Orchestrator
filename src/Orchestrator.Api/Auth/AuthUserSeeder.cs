using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Api.Auth;

public static class AuthUserSeeder
{
    public static async Task SeedAdminIfEmptyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OrchestratorDbContext>();
        var config = sp.GetRequiredService<IConfiguration>();
        var orchConfig = sp.GetRequiredService<IConfigSnapshotProvider>();
        var hasher = sp.GetRequiredService<IPasswordHasher<AppUserEntity>>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("AuthUserSeeder");

        // InMemory provider has no migrations; EnsureCreated covers local/dev.
        if (db.Database.IsInMemory())
            await db.Database.EnsureCreatedAsync(ct).ConfigureAwait(false);

        var username = FirstNonEmpty(
            config["Auth:SeedAdminUsername"],
            "admin").Trim();
        var password = FirstNonEmpty(
            config["Auth:SeedAdminPassword"],
            "TempAdmin123!");
        var displayName = FirstNonEmpty(
            config["Auth:SeedAdminDisplayName"],
            "Administrator").Trim();
        var employeeId = FirstNonEmpty(
            config["Auth:SeedAdminEmployeeId"],
            username).Trim();
        var ensureTempAdmin = config.GetValue("Auth:EnsureTempAdmin", true);

        var adminRole = orchConfig.Current.Orchestrator.Auth.AdminRole;
        if (string.IsNullOrWhiteSpace(adminRole))
            adminRole = "assistant_admin";
        var roles = $"orchestrator.user,orchestrator.admin,employee,{adminRole}";

        var existing = await db.Users
            .FirstOrDefaultAsync(u => u.Username == username, ct)
            .ConfigureAwait(false);

        if (existing is null)
        {
            // Legacy behavior: only auto-create when table empty, unless EnsureTempAdmin is on.
            if (!ensureTempAdmin && await db.Users.AnyAsync(ct).ConfigureAwait(false))
                return;

            var user = new AppUserEntity
            {
                Id = Guid.NewGuid(),
                Username = username,
                DisplayName = displayName,
                EmployeeId = employeeId,
                Roles = roles,
                IsActive = true,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            logger.LogWarning(
                "Created temporary admin login '{Username}'. Password comes from Auth:SeedAdminPassword.",
                user.Username);
            return;
        }

        if (!ensureTempAdmin)
            return;

        // Keep a known temporary admin usable for local/on-prem checks.
        existing.DisplayName = displayName;
        existing.EmployeeId = employeeId;
        existing.Roles = roles;
        existing.IsActive = true;
        existing.PasswordHash = hasher.HashPassword(existing, password);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        logger.LogWarning(
            "Reset temporary admin login '{Username}' from Auth:SeedAdmin* settings.",
            existing.Username);
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return string.Empty;
    }
}
