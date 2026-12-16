using System.Text.Json.Serialization;

namespace LlmGateway.Providers.OpenAiCompatible;

// Minimal DTOs for the OpenAI /v1/chat/completions and /v1/models wire format.
// Kept private to this provider — canonical LlmChatRequest/Response never
// leak these types outside the Providers project.

internal sealed class OaiChatRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<OaiMessage> Messages { get; set; } = new();
    [JsonPropertyName("temperature")] public double? Temperature { get; set; }
    [JsonPropertyName("top_p")] public double? TopP { get; set; }
    [JsonPropertyName("max_tokens")] public int? MaxTokens { get; set; }
    [JsonPropertyName("stop")] public List<string>? Stop { get; set; }
    [JsonPropertyName("stream")] public bool Stream { get; set; }
    [JsonPropertyName("tools")] public List<OaiTool>? Tools { get; set; }
    [JsonPropertyName("tool_choice")] public object? ToolChoice { get; set; }
    [JsonPropertyName("response_format")] public object? ResponseFormat { get; set; }
}

internal sealed class OaiMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string? Content { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("tool_call_id")] public string? ToolCallId { get; set; }
    [JsonPropertyName("tool_calls")] public List<OaiToolCall>? ToolCalls { get; set; }
}

internal sealed class OaiToolCall
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "function";
    [JsonPropertyName("function")] public OaiFunctionCall Function { get; set; } = new();

    /// <summary>Streaming fragment position; present on OpenAI-style streamed tool calls.</summary>
    [JsonPropertyName("index")] public int? Index { get; set; }
}

internal sealed class OaiFunctionCall
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("arguments")] public string? Arguments { get; set; }
}

internal sealed class OaiTool
{
    [JsonPropertyName("type")] public string Type { get; set; } = "function";
    [JsonPropertyName("function")] public OaiFunctionDef Function { get; set; } = new();
}

internal sealed class OaiFunctionDef
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("parameters")] public object? Parameters { get; set; }
}

internal sealed class OaiChatResponse
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("choices")] public List<OaiChoice> Choices { get; set; } = new();
    [JsonPropertyName("usage")] public OaiUsage? Usage { get; set; }
}

internal sealed class OaiChoice
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("message")] public OaiMessage? Message { get; set; }
    [JsonPropertyName("delta")] public OaiMessage? Delta { get; set; }
    [JsonPropertyName("finish_reason")] public string? FinishReason { get; set; }
}

internal sealed class OaiUsage
{
    [JsonPropertyName("prompt_tokens")] public int PromptTokens { get; set; }
    [JsonPropertyName("completion_tokens")] public int CompletionTokens { get; set; }
    [JsonPropertyName("total_tokens")] public int TotalTokens { get; set; }
}

internal sealed class OaiModelsResponse
{
    [JsonPropertyName("data")] public List<OaiModel> Data { get; set; } = new();
}

internal sealed class OaiModel
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("owned_by")] public string? OwnedBy { get; set; }
    [JsonPropertyName("created")] public long? Created { get; set; }
}

internal sealed class OaiEmbeddingRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("input")] public List<string> Input { get; set; } = new();
}

internal sealed class OaiEmbeddingResponse
{
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("data")] public List<OaiEmbeddingData> Data { get; set; } = new();
    [JsonPropertyName("usage")] public OaiUsage? Usage { get; set; }
}

internal sealed class OaiEmbeddingData
{
    [JsonPropertyName("embedding")] public List<float> Embedding { get; set; } = new();
    [JsonPropertyName("index")] public int Index { get; set; }
}
