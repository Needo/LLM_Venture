using System.Text.Json.Serialization;

namespace LlmGateway.Api.Dtos;

public sealed class CreateApplicationRequestDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class CreateApplicationResponseDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class CreateApiKeyRequestDto
{
    [JsonPropertyName("scopes")] public List<string> Scopes { get; set; } = new() { "llm.chat" };
    [JsonPropertyName("local_only")] public bool LocalOnly { get; set; }
    [JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; set; }
}

public sealed class CreateApiKeyResponseDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }

    /// <summary>Shown exactly once. Store it now — the gateway only keeps a hash.</summary>
    [JsonPropertyName("api_key")] public string ApiKey { get; set; } = "";
    [JsonPropertyName("key_prefix")] public string KeyPrefix { get; set; } = "";
    [JsonPropertyName("scopes")] public List<string> Scopes { get; set; } = new();
}
