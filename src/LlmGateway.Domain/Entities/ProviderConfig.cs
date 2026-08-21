namespace LlmGateway.Domain.Entities;

/// <summary>
/// Persisted configuration for a single provider instance
/// (e.g. one row for "local-lmstudio", one for "openai-prod").
/// </summary>
public class ProviderConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public required string Name { get; set; }

    /// <summary>"OpenAICompatible", "Ollama", "OpenAI", "Gemini", "Anthropic".</summary>
    public required string ProviderType { get; set; }

    public required string BaseUrl { get; set; }

    /// <summary>Reference to a secret (env var name / secret store key) — never the raw key itself.</summary>
    public string? ApiKeySecretRef { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Lower = tried first when multiple providers can serve the same alias.</summary>
    public int Priority { get; set; } = 100;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
