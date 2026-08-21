namespace LlmGateway.Api.Configuration;

/// <summary>Bound from the "Providers" configuration section (appsettings.json).</summary>
public sealed class ProviderInstanceConfig
{
    public string Name { get; set; } = "";

    /// <summary>"OpenAICompatible", "Ollama", or "OpenAI". Gemini/Anthropic land in Phase 2.</summary>
    public string ProviderType { get; set; } = "OpenAICompatible";

    public string BaseUrl { get; set; } = "";

    /// <summary>Name of a configuration key or environment variable holding the API key. Never the raw key.</summary>
    public string? ApiKeySecretRef { get; set; }

    public bool Enabled { get; set; } = true;
}
