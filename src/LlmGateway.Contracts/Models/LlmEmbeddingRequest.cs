namespace LlmGateway.Contracts.Models;

public sealed class LlmEmbeddingRequest
{
    public required string Model { get; init; }
    public required IReadOnlyList<string> Input { get; init; }
    public string? ProviderOverride { get; init; }
}
