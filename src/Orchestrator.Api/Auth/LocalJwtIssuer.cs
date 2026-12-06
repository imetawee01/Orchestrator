using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Api.Auth;

/// <summary>
/// App-issued RSA JWTs for local username/password login.
/// Persists the private key and public JWKS under the content/config root so tokens
/// survive process restarts and match <see cref="IConfigSnapshotProvider"/> auth settings.
/// </summary>
public sealed class LocalJwtIssuer : IDisposable
{
    public const string Kid = "orch-local-key";
    public const string SigningKeyFileName = "signing-key.pem";

    private readonly RSA _rsa;
    private readonly IConfigSnapshotProvider _config;
    private readonly IConfiguration _configuration;
    private readonly string _contentRoot;
    private readonly ILogger<LocalJwtIssuer> _logger;
    private readonly RsaSecurityKey _securityKey;
    private readonly object _jwksLock = new();

    public LocalJwtIssuer(
        IConfigSnapshotProvider config,
        IConfiguration configuration,
        IHostEnvironment env,
        ILogger<LocalJwtIssuer> logger)
    {
        _config = config;
        _configuration = configuration;
        _logger = logger;
        _contentRoot = ResolveContentRoot(env.ContentRootPath);
        _rsa = RSA.Create(2048);
        LoadOrCreateSigningKey();
        _securityKey = new RsaSecurityKey(_rsa) { KeyId = Kid };
    }

    public void EnsureJwksWritten()
    {
        if (!_configuration.GetValue("Auth:ManageLocalJwks", true))
        {
            _logger.LogInformation("Auth:ManageLocalJwks is false; skipping JWKS write.");
            return;
        }

        var auth = _config.Current.Orchestrator.Auth;
        if (string.IsNullOrWhiteSpace(auth.JwksFile))
        {
            _logger.LogWarning("No jwks_file configured; local login tokens will not validate.");
            return;
        }

        var path = ResolvePath(auth.JwksFile);
        lock (_jwksLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, CreateJwksJson());
        }

        _logger.LogInformation("Wrote local JWT JWKS to {Path}", path);
    }

    public (string Token, DateTimeOffset ExpiresAt) CreateToken(
        string employeeId,
        string displayName,
        IEnumerable<string> roles,
        TimeSpan? lifetime = null)
    {
        var auth = _config.Current.Orchestrator.Auth;
        var claims = new List<Claim>
        {
            new(auth.EmployeeIdClaim, employeeId),
            new(auth.DisplayNameClaim, displayName)
        };
        claims.AddRange(roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => new Claim(auth.RolesClaim, r.Trim())));

        var now = DateTime.UtcNow;
        var expires = now.Add(lifetime ?? TimeSpan.FromHours(12));
        var token = new JwtSecurityToken(
            auth.Issuer,
            auth.Audience,
            claims,
            now.AddMinutes(-1),
            expires,
            new SigningCredentials(_securityKey, SecurityAlgorithms.RsaSha256));

        return (new JwtSecurityTokenHandler().WriteToken(token), new DateTimeOffset(expires, TimeSpan.Zero));
    }

    private void LoadOrCreateSigningKey()
    {
        var auth = _config.Current.Orchestrator.Auth;
        var keyDir = !string.IsNullOrWhiteSpace(auth.JwksFile)
            ? Path.GetDirectoryName(ResolvePath(auth.JwksFile))
            : Path.Combine(_contentRoot, "config");
        keyDir ??= Path.Combine(_contentRoot, "config");
        Directory.CreateDirectory(keyDir);

        var keyPath = Path.Combine(keyDir, SigningKeyFileName);
        if (File.Exists(keyPath))
        {
            try
            {
                _rsa.ImportFromPem(File.ReadAllText(keyPath));
                _logger.LogInformation("Loaded local JWT signing key from {Path}", keyPath);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load signing key from {Path}; generating a new key", keyPath);
            }
        }

        var pem = _rsa.ExportRSAPrivateKeyPem();
        File.WriteAllText(keyPath, pem);
        _logger.LogInformation("Generated local JWT signing key at {Path}", keyPath);
    }

    private string CreateJwksJson()
    {
        var p = _rsa.ExportParameters(includePrivateParameters: false);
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

    private string ResolvePath(string relativeOrAbsolute)
    {
        if (Path.IsPathRooted(relativeOrAbsolute))
            return relativeOrAbsolute;
        return Path.Combine(_contentRoot, relativeOrAbsolute);
    }

    private static string ResolveContentRoot(string contentRoot)
    {
        var repoCandidate = Path.GetFullPath(Path.Combine(contentRoot, "..", ".."));
        return File.Exists(Path.Combine(repoCandidate, "ORCHESTRATOR_SPEC.md"))
            ? repoCandidate
            : contentRoot;
    }

    public void Dispose() => _rsa.Dispose();
}
