using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Persistence;

namespace Orchestrator.Infrastructure.Auth;

public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private static readonly Regex EmailRegex = new(
        @"^[^@\s]+@[^@\s]+\.[^@\s]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly char[] RoleSeparators = [',', ';', ' '];

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header)
            || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = header["Bearer ".Length..].Trim();
        if (!token.StartsWith(ApiKeyDefaults.KeyPrefix, StringComparison.Ordinal))
            return AuthenticateResult.NoResult();

        var email = Request.Headers[ApiKeyDefaults.UserEmailHeader].ToString().Trim();
        if (string.IsNullOrWhiteSpace(email))
        {
            return AuthenticateResult.Fail($"Missing required header {ApiKeyDefaults.UserEmailHeader}.");
        }

        if (!EmailRegex.IsMatch(email))
        {
            return AuthenticateResult.Fail($"Invalid {ApiKeyDefaults.UserEmailHeader} value.");
        }

        var db = Context.RequestServices.GetRequiredService<OrchestratorDbContext>();
        var hash = ApiKeyHasher.Hash(token);
        var key = await db.ApiKeys
            .FirstOrDefaultAsync(
                entity => entity.KeyHash == hash && entity.IsActive,
                Context.RequestAborted)
            .ConfigureAwait(false);

        if (key is null)
            return AuthenticateResult.Fail("Invalid API key.");

        key.LastUsedAtUtc = DateTimeOffset.UtcNow;
        try
        {
            await db.SaveChangesAsync(Context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Failed to update API key last-used timestamp");
        }

        var config = Context.RequestServices.GetRequiredService<IConfigSnapshotProvider>();
        var auth = config.Current.Orchestrator.Auth;
        var roles = (key.Roles ?? string.Empty)
            .Split(RoleSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var claims = new List<Claim>
        {
            new Claim(auth.EmployeeIdClaim, email),
            new Claim(auth.DisplayNameClaim, email),
            new Claim(ApiKeyDefaults.ApiKeyIdClaim, key.Id.ToString("D")),
            new Claim("auth_method", "api_key")
        };
        foreach (var role in roles)
            claims.Add(new Claim(auth.RolesClaim, role));

        var identity = new ClaimsIdentity(
            claims,
            ApiKeyDefaults.AuthenticationScheme,
            auth.DisplayNameClaim,
            auth.RolesClaim);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, ApiKeyDefaults.AuthenticationScheme);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
