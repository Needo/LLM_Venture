namespace LlmGateway.Providers.Gemini;

public sealed class GeminiOptions
{
    public required string Name { get; init; }

    /// <summary>Defaults to the public Generative Language API base URL if not set.</summary>
    public string BaseUrl { get; init; } = "https://generativelanguage.googleapis.com/v1beta";

    public string? ApiKey { get; init; }
}
