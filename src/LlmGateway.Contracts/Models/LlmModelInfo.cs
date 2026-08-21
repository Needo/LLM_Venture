namespace LlmGateway.Contracts.Models;

public sealed class LlmModelInfo
{
    public required string Id { get; init; }
    public required string Provider { get; init; }
    public string? OwnedBy { get; init; }
    public DateTimeOffset? Created { get; init; }
    public ProviderCapabilities? Capabilities { get; init; }
}
