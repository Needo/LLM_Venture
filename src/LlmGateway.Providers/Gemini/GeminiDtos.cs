using System.Text.Json.Serialization;

namespace LlmGateway.Providers.Gemini;

// Minimal DTOs for Gemini's generateContent / streamGenerateContent wire
// format. Kept internal to this provider — canonical LlmChatRequest/Response
// never leak these types outside the Providers project.

internal sealed class GeminiGenerateRequest
{
    [JsonPropertyName("contents")] public List<GeminiContent> Contents { get; set; } = new();
    [JsonPropertyName("systemInstruction")] public GeminiContent? SystemInstruction { get; set; }
    [JsonPropertyName("generationConfig")] public GeminiGenerationConfig? GenerationConfig { get; set; }
    [JsonPropertyName("tools")] public List<GeminiTool>? Tools { get; set; }
}

internal sealed class GeminiGenerationConfig
{
    [JsonPropertyName("temperature")] public double? Temperature { get; set; }
    [JsonPropertyName("topP")] public double? TopP { get; set; }
    [JsonPropertyName("maxOutputTokens")] public int? MaxOutputTokens { get; set; }
    [JsonPropertyName("stopSequences")] public List<string>? StopSequences { get; set; }
    [JsonPropertyName("responseMimeType")] public string? ResponseMimeType { get; set; }
}

internal sealed class GeminiContent
{
    /// <summary>"user" or "model". Omitted for systemInstruction.</summary>
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("parts")] public List<GeminiPart> Parts { get; set; } = new();
}

internal sealed class GeminiPart
{
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("functionCall")] public GeminiFunctionCall? FunctionCall { get; set; }
    [JsonPropertyName("functionResponse")] public GeminiFunctionResponse? FunctionResponse { get; set; }
}

internal sealed class GeminiFunctionCall
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("args")] public System.Text.Json.JsonElement Args { get; set; }
}

internal sealed class GeminiFunctionResponse
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("response")] public System.Text.Json.JsonElement Response { get; set; }
}

internal sealed class GeminiTool
{
    [JsonPropertyName("functionDeclarations")] public List<GeminiFunctionDeclaration> FunctionDeclarations { get; set; } = new();
}

internal sealed class GeminiFunctionDeclaration
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("parameters")] public System.Text.Json.JsonElement? Parameters { get; set; }
}

internal sealed class GeminiGenerateResponse
{
    [JsonPropertyName("candidates")] public List<GeminiCandidate> Candidates { get; set; } = new();
    [JsonPropertyName("usageMetadata")] public GeminiUsageMetadata? UsageMetadata { get; set; }
    [JsonPropertyName("modelVersion")] public string? ModelVersion { get; set; }
}

internal sealed class GeminiCandidate
{
    [JsonPropertyName("content")] public GeminiContent? Content { get; set; }
    [JsonPropertyName("finishReason")] public string? FinishReason { get; set; }
}

internal sealed class GeminiUsageMetadata
{
    [JsonPropertyName("promptTokenCount")] public int PromptTokenCount { get; set; }
    [JsonPropertyName("candidatesTokenCount")] public int CandidatesTokenCount { get; set; }
    [JsonPropertyName("totalTokenCount")] public int TotalTokenCount { get; set; }
}

internal sealed class GeminiModelsResponse
{
    [JsonPropertyName("models")] public List<GeminiModel> Models { get; set; } = new();
}

internal sealed class GeminiModel
{
    /// <summary>Wire form is "models/gemini-1.5-pro"; the leading "models/" is stripped before exposing to clients.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("displayName")] public string? DisplayName { get; set; }
}

internal sealed class GeminiEmbedRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("content")] public GeminiContent Content { get; set; } = new();
}

internal sealed class GeminiEmbedResponse
{
    [JsonPropertyName("embedding")] public GeminiEmbeddingValues? Embedding { get; set; }
}

internal sealed class GeminiEmbeddingValues
{
    [JsonPropertyName("values")] public List<float> Values { get; set; } = new();
}
