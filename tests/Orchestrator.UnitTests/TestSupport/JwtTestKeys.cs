using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Orchestrator.UnitTests.TestSupport;

public sealed class JwtTestKeys : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);

    public string Kid { get; } = "test-key-1";
    public RsaSecurityKey SecurityKey { get; }
    public SigningCredentials SigningCredentials { get; }

    public JwtTestKeys()
    {
        SecurityKey = new RsaSecurityKey(_rsa) { KeyId = Kid };
        SigningCredentials = new SigningCredentials(SecurityKey, SecurityAlgorithms.RsaSha256);
    }

    public string CreateJwksJson()
    {
        var parameters = _rsa.ExportParameters(includePrivateParameters: false);
        var key = new Dictionary<string, object?>
        {
            ["kty"] = "RSA",
            ["use"] = "sig",
            ["alg"] = "RS256",
            ["kid"] = Kid,
            ["n"] = Base64UrlEncoder.Encode(parameters.Modulus!),
            ["e"] = Base64UrlEncoder.Encode(parameters.Exponent!)
        };

        return JsonSerializer.Serialize(new { keys = new[] { key } });
    }

    public string CreateToken(
        string issuer,
        string audience,
        string oid,
        string? name = null,
        IEnumerable<string>? roles = null,
        DateTime? expires = null,
        DateTime? notBefore = null)
    {
        var claims = new List<Claim>
        {
            new("oid", oid),
            new(JwtRegisteredClaimNames.Sub, oid)
        };

        if (!string.IsNullOrWhiteSpace(name))
            claims.Add(new Claim("name", name));

        if (roles is not null)
        {
            foreach (var role in roles)
                claims.Add(new Claim("roles", role));
        }

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: notBefore ?? DateTime.UtcNow.AddMinutes(-1),
            expires: expires ?? DateTime.UtcNow.AddHours(1),
            signingCredentials: SigningCredentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public void Dispose() => _rsa.Dispose();
}
