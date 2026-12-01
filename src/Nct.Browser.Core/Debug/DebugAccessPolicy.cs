using System.Security.Cryptography;
using System.Text;

namespace Nct.Browser.Core.Debug;

/// <summary>Authorization for the opt-in loopback development server.</summary>
public sealed class DebugAccessPolicy
{
    private readonly byte[] secret;
    public DebugAccessPolicy(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            throw new ArgumentException("Debug secret must contain at least 32 UTF-8 bytes.", nameof(secret));
        this.secret = Encoding.UTF8.GetBytes(secret);
    }

    public bool Allows(string? host, string? origin, string? token)
    {
        if (!string.Equals(host, "127.0.0.1:8797", StringComparison.OrdinalIgnoreCase) || origin is not null || token is null)
            return false;
        var supplied = Encoding.UTF8.GetBytes(token);
        return CryptographicOperations.FixedTimeEquals(secret, supplied);
    }
}
