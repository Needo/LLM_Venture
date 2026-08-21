namespace LlmGateway.Application.Routing;

public sealed class RoutingOptions
{
    public const string SectionName = "Routing";

    /// <summary>Provider used when a request names a bare model id with no alias/provider match.</summary>
    public string? DefaultProvider { get; init; }

    /// <summary>Provider type names (from ProviderConfig.ProviderType) considered "local" for local-only enforcement.</summary>
    public string[] LocalProviderTypes { get; init; } = { "Ollama", "OpenAICompatible" };

    /// <summary>Static aliases defined in configuration, merged with any stored in the database.</summary>
    public Dictionary<string, RoutingAliasEntry> Aliases { get; init; } = new();
}

public sealed class RoutingAliasEntry
{
    public required string Provider { get; init; }
    public required string Model { get; init; }
}
