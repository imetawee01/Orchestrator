using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Orchestrator.IntegrationTests.Support;

public sealed class TestAuth : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);
    public string Kid { get; } = "integ-key";
    public string Issuer { get; } = "https://login.test/v2.0";
    public string Audience { get; } = "api://orch-test";
    public RsaSecurityKey SecurityKey { get; }

    public TestAuth()
    {
        SecurityKey = new RsaSecurityKey(_rsa) { KeyId = Kid };
    }

    public string CreateJwksJson()
    {
        var p = _rsa.ExportParameters(false);
        return JsonSerializer.Serialize(new
        {
            keys = new[]
            {
                new Dictionary<string, string>
                {
                    ["kty"] = "RSA",
                    ["kid"] = Kid,
                    ["use"] = "sig",
                    ["alg"] = "RS256",
                    ["n"] = Base64UrlEncoder.Encode(p.Modulus!),
                    ["e"] = Base64UrlEncoder.Encode(p.Exponent!)
                }
            }
        });
    }

    public string CreateToken(string oid, string name, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new("oid", oid),
            new("name", name)
        };
        claims.AddRange(roles.Select(r => new Claim("roles", r)));

        var token = new JwtSecurityToken(
            Issuer,
            Audience,
            claims,
            DateTime.UtcNow.AddMinutes(-1),
            DateTime.UtcNow.AddHours(1),
            new SigningCredentials(SecurityKey, SecurityAlgorithms.RsaSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public void Dispose() => _rsa.Dispose();
}
