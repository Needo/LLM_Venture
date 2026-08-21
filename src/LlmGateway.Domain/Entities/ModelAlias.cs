namespace LlmGateway.Domain.Entities;

/// <summary>
/// Maps a friendly alias (e.g. "local-fast", "cloud-smart") to a concrete
/// provider + model, used by the router.
/// </summary>
public class ModelAlias
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public required string Alias { get; set; }
    public required string ProviderName { get; set; }
    public required string ModelName { get; set; }
    public int Priority { get; set; } = 100;
    public bool Enabled { get; set; } = true;
}
