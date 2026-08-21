namespace LlmGateway.Providers.Ollama;

public sealed class OllamaOptions
{
    public required string Name { get; init; }
    public required string BaseUrl { get; init; }
}
