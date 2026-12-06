using System.Security.Cryptography;
using System.Text;

namespace Orchestrator.Core.Tracing;

public interface IEmployeeKeyHasher
{
    string Hash(string employeeId);
}

/// <summary>
/// Pseudonymous employee key: HMAC-SHA256 hex of the employee ID.
/// </summary>
public sealed class EmployeeKeyHasher : IEmployeeKeyHasher
{
    private readonly byte[] _key;

    public EmployeeKeyHasher(string hmacKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hmacKey);
        _key = Encoding.UTF8.GetBytes(hmacKey);
    }

    public string Hash(string employeeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeId);
        var hash = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(employeeId));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
