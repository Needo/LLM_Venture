namespace LlmGateway.Domain.Entities;

/// <summary>A registered client application that owns API keys and usage.</summary>
public class ApplicationEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<ApiKey> ApiKeys { get; set; } = new();
}
