namespace LlmGateway.Api.Configuration;

public sealed class AdminOptions
{
    public const string SectionName = "Admin";

    /// <summary>
    /// Shared secret used only to bootstrap the very first application/API key.
    /// Set via the ADMIN__BOOTSTRAPKEY environment variable or user-secrets in
    /// development — never commit a real value to appsettings.json.
    /// </summary>
    public string? BootstrapKey { get; init; }
}
