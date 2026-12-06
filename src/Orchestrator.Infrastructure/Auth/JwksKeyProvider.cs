using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Infrastructure.Auth;

public interface IJwksKeyProvider
{
    Task<IReadOnlyList<SecurityKey>> GetSigningKeysAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Loads JWKS from a local file and/or URL, caches keys, and refreshes on a schedule.
/// Prefer the file path when the host has no internet.
/// </summary>
public sealed class JwksKeyProvider : IJwksKeyProvider, IDisposable
{
    private readonly IConfigSnapshotProvider _config;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly string _contentRoot;
    private readonly ILogger<JwksKeyProvider> _logger;
    private readonly TimeSpan _refreshInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentBag<(IReadOnlyList<SecurityKey> Keys, DateTimeOffset LoadedAt)> _cache = new();
    private readonly Timer _timer;

    public JwksKeyProvider(
        IConfigSnapshotProvider config,
        string contentRoot,
        ILogger<JwksKeyProvider> logger,
        IHttpClientFactory? httpClientFactory = null,
        TimeSpan? refreshInterval = null)
    {
        _config = config;
        _contentRoot = contentRoot;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _refreshInterval = refreshInterval ?? TimeSpan.FromMinutes(30);
        _timer = new Timer(_ => _ = RefreshSafeAsync(), null, _refreshInterval, _refreshInterval);
    }

    public async Task<IReadOnlyList<SecurityKey>> GetSigningKeysAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(out var cached) && cached.Keys.Count > 0)
            return cached.Keys;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(out cached) && cached.Keys.Count > 0)
                return cached.Keys;

            var keys = await LoadKeysAsync(cancellationToken).ConfigureAwait(false);
            _cache.Set((keys, DateTimeOffset.UtcNow));
            return keys;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshSafeAsync()
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var keys = await LoadKeysAsync(CancellationToken.None).ConfigureAwait(false);
                if (keys.Count > 0)
                    _cache.Set((keys, DateTimeOffset.UtcNow));
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "JWKS refresh failed; keeping cached keys.");
        }
    }

    private async Task<IReadOnlyList<SecurityKey>> LoadKeysAsync(CancellationToken cancellationToken)
    {
        var auth = _config.Current.Orchestrator.Auth;
        string? json = null;

        if (!string.IsNullOrWhiteSpace(auth.JwksFile))
        {
            var path = Path.IsPathRooted(auth.JwksFile)
                ? auth.JwksFile
                : Path.Combine(_contentRoot, auth.JwksFile);

            if (File.Exists(path))
            {
                json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _logger.LogWarning("JWKS file not found at {Path}", path);
            }
        }

        if (json is null && !string.IsNullOrWhiteSpace(auth.JwksUrl) && _httpClientFactory is not null)
        {
            var client = _httpClientFactory.CreateClient("jwks");
            json = await client.GetStringAsync(auth.JwksUrl, cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(json))
            return [];

        return ParseJwks(json);
    }

    internal static IReadOnlyList<SecurityKey> ParseJwks(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("keys", out var keysEl) || keysEl.ValueKind != JsonValueKind.Array)
            return [];

        var keys = new List<SecurityKey>();
        foreach (var key in keysEl.EnumerateArray())
        {
            var kty = key.TryGetProperty("kty", out var ktyEl) ? ktyEl.GetString() : null;
            if (!string.Equals(kty, "RSA", StringComparison.OrdinalIgnoreCase))
                continue;

            var n = key.GetProperty("n").GetString();
            var e = key.GetProperty("e").GetString();
            if (string.IsNullOrWhiteSpace(n) || string.IsNullOrWhiteSpace(e))
                continue;

            var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters
            {
                Modulus = Base64UrlEncoder.DecodeBytes(n),
                Exponent = Base64UrlEncoder.DecodeBytes(e)
            });

            var securityKey = new RsaSecurityKey(rsa);
            if (key.TryGetProperty("kid", out var kidEl))
                securityKey.KeyId = kidEl.GetString();

            keys.Add(securityKey);
        }

        return keys;
    }

    public void Dispose()
    {
        _timer.Dispose();
        _gate.Dispose();
    }

    private sealed class ConcurrentBag<T>
    {
        private T? _value;
        private int _hasValue;

        public bool TryGetValue(out T value)
        {
            if (Interlocked.CompareExchange(ref _hasValue, 1, 1) == 1 && _value is not null)
            {
                value = _value;
                return true;
            }

            value = default!;
            return false;
        }

        public void Set(T value)
        {
            _value = value;
            Interlocked.Exchange(ref _hasValue, 1);
        }
    }
}
