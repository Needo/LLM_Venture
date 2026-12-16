using System.Text.Json.Serialization;

namespace LlmGateway.Api.Dtos;

// Public, OpenAI-compatible wire contracts for POST /v1/chat/completions.
// These are intentionally separate from the canonical LlmChatRequest/Response
// so the public API surface can evolve independently of internal models.

public sealed class ChatCompletionRequestDto
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<ChatMessageDto> Messages { get; set; } = new();
    [JsonPropertyName("temperature")] public double? Temperature { get; set; }
    [JsonPropertyName("top_p")] public double? TopP { get; set; }
    [JsonPropertyName("max_tokens")] public int? MaxTokens { get; set; }
    [JsonPropertyName("stop")] public List<string>? Stop { get; set; }
    [JsonPropertyName("stream")] public bool Stream { get; set; }
    [JsonPropertyName("tools")] public List<ToolDefinitionDto>? Tools { get; set; }
    [JsonPropertyName("tool_choice")] public object? ToolChoice { get; set; }
    [JsonPropertyName("response_format")] public ResponseFormatDto? ResponseFormat { get; set; }

    /// <summary>Gateway extension: force a specific configured provider by name.</summary>
    [JsonPropertyName("provider")] public string? Provider { get; set; }
}

public sealed class ResponseFormatDto
{
    [JsonPropertyName("type")] public string Type { get; set; } = "text";
}

public sealed class ChatMessageDto
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string? Content { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("tool_call_id")] public string? ToolCallId { get; set; }
    [JsonPropertyName("tool_calls")] public List<ToolCallDto>? ToolCalls { get; set; }
}

public sealed class ToolCallDto
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "function";
    [JsonPropertyName("function")] public FunctionCallDto Function { get; set; } = new();

    /// <summary>
    /// OpenAI streaming position index for tool-call fragments. Omitted when the
    /// provider delivered complete (unindexed) tool calls.
    /// </summary>
    [JsonPropertyName("index")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Index { get; set; }
}

public sealed class FunctionCallDto
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("arguments")] public string? Arguments { get; set; }
}

public sealed class ToolDefinitionDto
{
    [JsonPropertyName("type")] public string Type { get; set; } = "function";
    [JsonPropertyName("function")] public FunctionDefDto Function { get; set; } = new();
}

public sealed class FunctionDefDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("parameters")] public System.Text.Json.JsonElement? Parameters { get; set; }
}

public sealed class ChatCompletionResponseDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("object")] public string Object { get; set; } = "chat.completion";
    [JsonPropertyName("created")] public long Created { get; set; }
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
    [JsonPropertyName("choices")] public List<ChatChoiceDto> Choices { get; set; } = new();
    [JsonPropertyName("usage")] public UsageDto? Usage { get; set; }
}

public sealed class ChatChoiceDto
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("message")] public ChatMessageDto Message { get; set; } = new();
    [JsonPropertyName("finish_reason")] public string FinishReason { get; set; } = "stop";
}

public sealed class UsageDto
{
    [JsonPropertyName("prompt_tokens")] public int PromptTokens { get; set; }
    [JsonPropertyName("completion_tokens")] public int CompletionTokens { get; set; }
    [JsonPropertyName("total_tokens")] public int TotalTokens { get; set; }
}

// Streaming chunk shape (OpenAI "chat.completion.chunk").

public sealed class ChatCompletionChunkDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("object")] public string Object { get; set; } = "chat.completion.chunk";
    [JsonPropertyName("created")] public long Created { get; set; }
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
    [JsonPropertyName("choices")] public List<ChatChunkChoiceDto> Choices { get; set; } = new();
    [JsonPropertyName("usage")] public UsageDto? Usage { get; set; }
}

public sealed class ChatChunkChoiceDto
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("delta")] public ChatMessageDto Delta { get; set; } = new();
    [JsonPropertyName("finish_reason")] public string? FinishReason { get; set; }
}

// GET /v1/models

public sealed class ModelListResponseDto
{
    [JsonPropertyName("object")] public string Object { get; set; } = "list";
    [JsonPropertyName("data")] public List<ModelDto> Data { get; set; } = new();
}

public sealed class ModelDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("object")] public string Object { get; set; } = "model";
    [JsonPropertyName("owned_by")] public string OwnedBy { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
}

// POST /v1/embeddings

public sealed class EmbeddingRequestDto
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("input")] public List<string> Input { get; set; } = new();
    [JsonPropertyName("provider")] public string? Provider { get; set; }
}

public sealed class EmbeddingResponseDto
{
    [JsonPropertyName("object")] public string Object { get; set; } = "list";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
    [JsonPropertyName("data")] public List<EmbeddingDataDto> Data { get; set; } = new();
    [JsonPropertyName("usage")] public UsageDto? Usage { get; set; }
}

public sealed class EmbeddingDataDto
{
    [JsonPropertyName("object")] public string Object { get; set; } = "embedding";
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("embedding")] public IReadOnlyList<float> Embedding { get; set; } = Array.Empty<float>();
}

// Gateway error envelope (section 23 of the plan).

public sealed class GatewayErrorResponseDto
{
    [JsonPropertyName("error")] public GatewayErrorDto Error { get; set; } = new();
}

public sealed class GatewayErrorDto
{
    [JsonPropertyName("code")] public string Code { get; set; } = "internal_error";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("request_id")] public string RequestId { get; set; } = "";
}
