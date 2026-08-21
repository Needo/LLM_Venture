namespace LlmGateway.Contracts.Abstractions;

/// <summary>
/// Identity/permission context resolved from the caller's API key or JWT,
/// passed down into routing decisions.
/// </summary>
public sealed class ClientContext
{
    public required string ApplicationId { get; init; }
    public string? UserId { get; init; }
    public IReadOnlyCollection<string> Scopes { get; init; } = Array.Empty<string>();

    /// <summary>When true the router must never fall back to a cloud provider.</summary>
    public bool LocalOnly { get; init; }

    public bool HasScope(string scope) =>
        Scopes.Contains(scope, StringComparer.OrdinalIgnoreCase) || Scopes.Contains("*");
}
