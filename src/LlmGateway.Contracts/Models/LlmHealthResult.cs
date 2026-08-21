namespace LlmGateway.Contracts.Models;

public sealed class LlmHealthResult
{
    public required string Provider { get; init; }
    public required bool IsHealthy { get; init; }
    public string? Message { get; init; }
    public TimeSpan? Latency { get; init; }
}
