namespace LlmGateway.Providers.Anthropic;

public sealed class AnthropicOptions
{
    public required string Name { get; init; }

    public string BaseUrl { get; init; } = "https://api.anthropic.com";

    public string? ApiKey { get; init; }

    public string ApiVersion { get; init; } = "2023-06-01";

    /// <summary>Anthropic's Messages API requires max_tokens; used when the client doesn't supply one.</summary>
    public int DefaultMaxTokens { get; init; } = 4096;
}
