namespace LlmGateway.Contracts.Models;

public sealed class ProviderCapabilities
{
    public bool Chat { get; init; } = true;
    public bool Streaming { get; init; }
    public bool Embeddings { get; init; }
    public bool ToolCalling { get; init; }
    public bool Vision { get; init; }
    public bool JsonMode { get; init; }
    public bool Reasoning { get; init; }
    public bool UsageReporting { get; init; }
}
