namespace LlmGateway.Contracts.Models;

/// <summary>
/// A single canonical chat message, provider-agnostic.
/// </summary>
public sealed class LlmMessage
{
    /// <summary>"system", "user", "assistant", or "tool".</summary>
    public required string Role { get; init; }

    /// <summary>Plain text content. Null when the message only carries tool calls.</summary>
    public string? Content { get; init; }

    /// <summary>Optional name (e.g. tool name for role="tool").</summary>
    public string? Name { get; init; }

    /// <summary>Set when role="tool"; the id of the tool call this message answers.</summary>
    public string? ToolCallId { get; init; }

    /// <summary>Tool calls requested by the assistant in this message, if any.</summary>
    public IReadOnlyList<LlmToolCall>? ToolCalls { get; init; }

    /// <summary>Optional base64 image attachments for vision-capable models.</summary>
    public IReadOnlyList<LlmImageAttachment>? Images { get; init; }
}

public sealed class LlmImageAttachment
{
    /// <summary>"base64" or "url".</summary>
    public required string Type { get; init; }
    public required string Data { get; init; }
    public string? MediaType { get; init; }
}

public sealed class LlmToolCall
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Raw JSON-encoded arguments as produced by the model.</summary>
    public required string ArgumentsJson { get; init; }

    /// <summary>
    /// Positional index of this tool call within the assistant message, when the
    /// upstream protocol carries one (OpenAI-style streaming fragments do). Null
    /// for providers that deliver complete, unindexed tool calls (Gemini, Ollama).
    /// </summary>
    public int? Index { get; init; }
}
