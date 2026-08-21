namespace LlmGateway.Contracts.Models;

public sealed class LlmEmbeddingResponse
{
    public required string Model { get; init; }
    public required string Provider { get; init; }
    public required IReadOnlyList<IReadOnlyList<float>> Embeddings { get; init; }
    public LlmUsage? Usage { get; init; }
}
