using System.Text.Json.Serialization;

namespace LlmGateway.Providers.Ollama;

internal sealed class OllamaChatRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<OllamaMessage> Messages { get; set; } = new();
    [JsonPropertyName("stream")] public bool Stream { get; set; }
    [JsonPropertyName("options")] public OllamaRequestOptions? Options { get; set; }
    [JsonPropertyName("tools")] public List<OllamaTool>? Tools { get; set; }
}

/// <summary>Ollama tool definition — same shape as the OpenAI one.</summary>
internal sealed class OllamaTool
{
    [JsonPropertyName("type")] public string Type { get; set; } = "function";
    [JsonPropertyName("function")] public OllamaToolFunctionDef Function { get; set; } = new();
}

internal sealed class OllamaToolFunctionDef
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("parameters")] public System.Text.Json.JsonElement? Parameters { get; set; }
}

/// <summary>A tool call as delivered by Ollama inside a response message. Ollama carries no call id.</summary>
internal sealed class OllamaToolCall
{
    [JsonPropertyName("function")] public OllamaToolCallFunction Function { get; set; } = new();
}

internal sealed class OllamaToolCallFunction
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    /// <summary>Ollama sends arguments as a JSON object, not a string.</summary>
    [JsonPropertyName("arguments")] public System.Text.Json.JsonElement? Arguments { get; set; }
}

internal sealed class OllamaRequestOptions
{
    [JsonPropertyName("temperature")] public double? Temperature { get; set; }
    [JsonPropertyName("top_p")] public double? TopP { get; set; }
    [JsonPropertyName("num_predict")] public int? NumPredict { get; set; }
    [JsonPropertyName("stop")] public List<string>? Stop { get; set; }
}

internal sealed class OllamaMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string? Content { get; set; }
    [JsonPropertyName("tool_calls")] public List<OllamaToolCall>? ToolCalls { get; set; }
}

internal sealed class OllamaChatResponseLine
{
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("message")] public OllamaMessage? Message { get; set; }
    [JsonPropertyName("done")] public bool Done { get; set; }
    [JsonPropertyName("done_reason")] public string? DoneReason { get; set; }
    [JsonPropertyName("prompt_eval_count")] public int? PromptEvalCount { get; set; }
    [JsonPropertyName("eval_count")] public int? EvalCount { get; set; }
}

internal sealed class OllamaTagsResponse
{
    [JsonPropertyName("models")] public List<OllamaTagModel> Models { get; set; } = new();
}

internal sealed class OllamaTagModel
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("modified_at")] public DateTimeOffset? ModifiedAt { get; set; }
}

internal sealed class OllamaEmbeddingsRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("input")] public List<string> Input { get; set; } = new();
}

internal sealed class OllamaEmbeddingsResponse
{
    [JsonPropertyName("embeddings")] public List<List<float>> Embeddings { get; set; } = new();
}
