namespace LlmGateway.Domain.Entities;

/// <summary>
/// Persisted API key. Only the salted hash is stored; the plaintext key
/// is shown to the caller exactly once at creation time.
/// </summary>
public class ApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApplicationId { get; set; }
    public ApplicationEntity? Application { get; set; }

    /// <summary>Non-secret prefix shown in UIs/logs to identify the key, e.g. "gw_live_ab12".</summary>
    public required string KeyPrefix { get; set; }

    /// <summary>SHA-256 hash (hex) of the full key.</summary>
    public required string KeyHash { get; set; }

    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>Comma-separated scopes, e.g. "llm.chat,llm.embeddings".</summary>
    public string Scopes { get; set; } = "llm.chat";

    /// <summary>Optional comma-separated CIDR/IP allowlist.</summary>
    public string? IpAllowlist { get; set; }

    /// <summary>When true, the router must never fall back from local to cloud providers for this key.</summary>
    public bool LocalOnly { get; set; }

    public bool IsUsable(DateTimeOffset now) =>
        Enabled && RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);
}
