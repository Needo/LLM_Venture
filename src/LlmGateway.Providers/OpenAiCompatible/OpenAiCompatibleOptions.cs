namespace LlmGateway.Providers.OpenAiCompatible;

/// <summary>
/// Resolved (secret-free-in-config) options for one OpenAI-compatible
/// provider instance. ApiKey is resolved from a secret provider before
/// this object is constructed — never bind it directly from appsettings.
/// </summary>
public sealed class OpenAiCompatibleOptions
{
    public required string Name { get; init; }
    public required string BaseUrl { get; init; }
    public string? ApiKey { get; init; }

    /// <summary>Reported capabilities; generic servers vary in what they actually support.</summary>
    public bool SupportsStreaming { get; init; } = true;
    public bool SupportsEmbeddings { get; init; } = true;
    public bool SupportsToolCalling { get; init; } = true;
}
