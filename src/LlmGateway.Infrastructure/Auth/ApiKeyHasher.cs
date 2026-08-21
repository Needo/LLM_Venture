using System.Security.Cryptography;
using System.Text;

namespace LlmGateway.Infrastructure.Auth;

/// <summary>
/// Deterministic SHA-256 hashing for API keys, so lookups can use
/// an indexed equality match without storing plaintext keys.
/// A per-key random secret component keeps generated keys unguessable;
/// this hash is only used for storage/lookup, not as a password KDF.
/// </summary>
public static class ApiKeyHasher
{
    public static string Hash(string plaintextKey)
    {
        var bytes = Encoding.UTF8.GetBytes(plaintextKey);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Generates a new plaintext key in the form gw_&lt;env&gt;_&lt;32 random hex chars&gt;.</summary>
    public static (string Plaintext, string Prefix) GenerateKey(string environmentTag = "live")
    {
        var randomBytes = RandomNumberGenerator.GetBytes(24);
        var random = Convert.ToHexString(randomBytes).ToLowerInvariant();
        var plaintext = $"gw_{environmentTag}_{random}";
        var prefix = plaintext[..Math.Min(12, plaintext.Length)];
        return (plaintext, prefix);
    }
}
