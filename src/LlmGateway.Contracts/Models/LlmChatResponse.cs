namespace LlmGateway.Contracts.Models;

public sealed class LlmChatResponse
{
    public required string Id { get; init; }
    public required string Model { get; init; }
    public required string Provider { get; init; }
    public required LlmMessage Message { get; init; }

    /// <summary>"stop", "length", "tool_calls", "content_filter", or provider-specific value normalized best-effort.</summary>
    public required string FinishReason { get; init; }

    public LlmUsage? Usage { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
