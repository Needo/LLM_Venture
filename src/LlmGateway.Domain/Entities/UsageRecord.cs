namespace LlmGateway.Domain.Entities;

public class UsageRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public required string RequestId { get; set; }
    public string? CorrelationId { get; set; }

    public Guid? ApplicationId { get; set; }
    public string? UserId { get; set; }

    public required string Provider { get; set; }
    public required string Model { get; set; }

    public DateTimeOffset RequestTimestamp { get; set; }
    public DateTimeOffset? CompletionTimestamp { get; set; }

    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }

    public decimal? EstimatedCost { get; set; }
    public long DurationMs { get; set; }

    public bool Success { get; set; }
    public string? ErrorCategory { get; set; }
}
