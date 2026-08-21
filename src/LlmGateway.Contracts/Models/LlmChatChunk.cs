namespace LlmGateway.Contracts.Models;

/// <summary>
/// A single streamed delta, normalized from whatever SSE/NDJSON shape
/// the underlying provider uses.
/// </summary>
public sealed class LlmChatChunk
{
    public required string Id { get; init; }
    public required string Model { get; init; }
    public required string Provider { get; init; }

    /// <summary>Incremental text content for this chunk, if any.</summary>
    public string? DeltaContent { get; init; }

    /// <summary>Incremental tool-call deltas, if any.</summary>
    public IReadOnlyList<LlmToolCall>? DeltaToolCalls { get; init; }

    /// <summary>Non-null only on the terminal chunk.</summary>
    public string? FinishReason { get; init; }

    /// <summary>Populated on the terminal chunk when the provider reports usage.</summary>
    public LlmUsage? Usage { get; init; }

    public bool IsFinal { get; init; }
}
