using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Orchestrator.Core.Auth;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Infrastructure.Auth;

public interface IJwtTokenValidator
{
    Task<EmployeePrincipal?> ValidateAsync(string token, CancellationToken cancellationToken = default);
}

public sealed class JwtTokenValidator : IJwtTokenValidator
{
    private readonly IJwksKeyProvider _keys;
    private readonly Func<AuthOptions> _authOptions;

    public JwtTokenValidator(IJwksKeyProvider keys, Func<AuthOptions> authOptions)
    {
        _keys = keys;
        _authOptions = authOptions;
    }

    public async Task<EmployeePrincipal?> ValidateAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var auth = _authOptions();
        var signingKeys = await _keys.GetSigningKeysAsync(cancellationToken).ConfigureAwait(false);
        if (signingKeys.Count == 0)
            return null;

        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = auth.Issuer,
            ValidateAudience = true,
            ValidAudience = auth.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
            NameClaimType = auth.DisplayNameClaim,
            RoleClaimType = auth.RolesClaim
        };

        var handler = new JwtSecurityTokenHandler
        {
            MapInboundClaims = false
        };

        try
        {
            var principal = handler.ValidateToken(token, parameters, out _);
            var employeeId = principal.FindFirst(auth.EmployeeIdClaim)?.Value
                             ?? principal.FindFirst("oid")?.Value;
            if (string.IsNullOrWhiteSpace(employeeId))
                return null;

            var displayName = principal.FindFirst(auth.DisplayNameClaim)?.Value
                              ?? principal.FindFirst("preferred_username")?.Value
                              ?? employeeId;

            var roles = principal.FindAll(auth.RolesClaim)
                .Select(c => c.Value)
                .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value))
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Entra sometimes encodes roles as a JSON array in a single claim.
            if (roles.Count == 1 && roles[0].StartsWith('[') && roles[0].EndsWith(']'))
            {
                try
                {
                    roles = System.Text.Json.JsonSerializer.Deserialize<List<string>>(roles[0]) ?? roles;
                }
                catch (System.Text.Json.JsonException)
                {
                    // keep as-is
                }
            }

            return new EmployeePrincipal(employeeId, displayName, roles, token);
        }
        catch (SecurityTokenException)
        {
            return null;
        }
    }
}
