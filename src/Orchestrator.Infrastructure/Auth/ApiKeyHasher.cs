using System.Security.Cryptography;
using System.Text;

namespace Orchestrator.Infrastructure.Auth;

public static class ApiKeyHasher
{
    public static string Hash(string rawKey)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawKey));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string CreateRawKey()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return ApiKeyDefaults.KeyPrefix + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string PublicPrefix(string rawKey)
    {
        if (string.IsNullOrEmpty(rawKey))
            return string.Empty;
        var take = Math.Min(16, rawKey.Length);
        return rawKey[..take];
    }
}
