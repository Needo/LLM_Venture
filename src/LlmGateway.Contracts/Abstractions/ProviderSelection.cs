namespace LlmGateway.Contracts.Abstractions;

public sealed class ProviderSelection
{
    public required string ProviderName { get; init; }
    public required string ResolvedModel { get; init; }

    /// <summary>Ordered fallback providers to try if the primary selection fails, honoring policy.</summary>
    public IReadOnlyList<string> FallbackProviders { get; init; } = Array.Empty<string>();
}
