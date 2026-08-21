namespace LlmGateway.Contracts.Models;

/// <summary>
/// Canonical, provider-agnostic chat request. This is what
/// ILlmRouter and ILlmProvider operate on internally.
/// </summary>
public sealed class LlmChatRequest
{
    /// <summary>Model name or alias as requested by the client (e.g. "auto", "local-fast", "gpt-4o-mini").</summary>
    public required string Model { get; init; }

    public required IReadOnlyList<LlmMessage> Messages { get; init; }

    public double? Temperature { get; init; }
    public double? TopP { get; init; }
    public int? MaxTokens { get; init; }
    public IReadOnlyList<string>? Stop { get; init; }

    public bool Stream { get; init; }

    public IReadOnlyList<LlmToolDefinition>? Tools { get; init; }
    public LlmToolChoice? ToolChoice { get; init; }

    /// <summary>"text" or "json_object" — mirrors OpenAI response_format where supported.</summary>
    public string? ResponseFormat { get; init; }

    /// <summary>Explicit provider override requested by the client (e.g. "ollama", "openai"). Null = let the router decide.</summary>
    public string? ProviderOverride { get; init; }

    /// <summary>Free-form metadata for logging/tracing (not sent to the provider).</summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }
}
