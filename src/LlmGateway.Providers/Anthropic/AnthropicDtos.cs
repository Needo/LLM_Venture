using System.Text.Json.Serialization;

namespace LlmGateway.Providers.Anthropic;

// Minimal DTOs for Anthropic's Messages API wire format. Kept internal to
// this provider — canonical LlmChatRequest/Response never leak these types
// outside the Providers project.

internal sealed class AnthropicMessagesRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; }
    [JsonPropertyName("messages")] public List<AnthropicMessage> Messages { get; set; } = new();
    [JsonPropertyName("system")] public string? System { get; set; }
    [JsonPropertyName("temperature")] public double? Temperature { get; set; }
    [JsonPropertyName("top_p")] public double? TopP { get; set; }
    [JsonPropertyName("stop_sequences")] public List<string>? StopSequences { get; set; }
    [JsonPropertyName("stream")] public bool Stream { get; set; }
    [JsonPropertyName("tools")] public List<AnthropicTool>? Tools { get; set; }
    [JsonPropertyName("tool_choice")] public object? ToolChoice { get; set; }
}

internal sealed class AnthropicMessage
{
    /// <summary>"user" or "assistant" — Anthropic has no "system" or "tool" role in the messages array.</summary>
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public List<AnthropicContentBlock> Content { get; set; } = new();
}

internal sealed class AnthropicContentBlock
{
    [JsonPropertyName("type")] public string Type { get; set; } = "text";
    [JsonPropertyName("text")] public string? Text { get; set; }

    // tool_use (assistant turn)
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("input")] public System.Text.Json.JsonElement? Input { get; set; }

    // tool_result (user turn responding to a tool_use)
    [JsonPropertyName("tool_use_id")] public string? ToolUseId { get; set; }
    [JsonPropertyName("content")] public string? ResultContent { get; set; }
}

internal sealed class AnthropicTool
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("input_schema")] public System.Text.Json.JsonElement? InputSchema { get; set; }
}

internal sealed class AnthropicMessagesResponse
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("role")] public string Role { get; set; } = "assistant";
    [JsonPropertyName("content")] public List<AnthropicContentBlock> Content { get; set; } = new();
    [JsonPropertyName("stop_reason")] public string? StopReason { get; set; }
    [JsonPropertyName("usage")] public AnthropicUsage? Usage { get; set; }
}

internal sealed class AnthropicUsage
{
    [JsonPropertyName("input_tokens")] public int InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public int OutputTokens { get; set; }
}

// Streaming events (SSE): message_start, content_block_start, content_block_delta,
// content_block_stop, message_delta, message_stop, ping.

internal sealed class AnthropicStreamEvent
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("message")] public AnthropicMessagesResponse? Message { get; set; }
    [JsonPropertyName("index")] public int? Index { get; set; }
    [JsonPropertyName("delta")] public AnthropicStreamDelta? Delta { get; set; }
    [JsonPropertyName("usage")] public AnthropicUsage? Usage { get; set; }

    /// <summary>Set on content_block_start — the block being opened ("text" or "tool_use").</summary>
    [JsonPropertyName("content_block")] public AnthropicContentBlock? ContentBlock { get; set; }
}

internal sealed class AnthropicStreamDelta
{
    /// <summary>"text_delta" | "input_json_delta" for content_block_delta; stop_reason fields for message_delta.</summary>
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("partial_json")] public string? PartialJson { get; set; }
    [JsonPropertyName("stop_reason")] public string? StopReason { get; set; }
}

internal sealed class AnthropicModelsResponse
{
    [JsonPropertyName("data")] public List<AnthropicModel> Data { get; set; } = new();
}

internal sealed class AnthropicModel
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
}
