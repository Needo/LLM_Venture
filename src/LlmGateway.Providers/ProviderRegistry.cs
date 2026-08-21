using LlmGateway.Contracts.Abstractions;

namespace LlmGateway.Providers;

/// <summary>
/// Runtime lookup of configured provider instances by name, used by the
/// router and by controllers that need to call a specific provider.
/// </summary>
public interface IProviderRegistry
{
    ILlmProvider? GetByName(string providerName);
    IReadOnlyList<ILlmProvider> GetAll();
}

public sealed class ProviderRegistry : IProviderRegistry
{
    private readonly IReadOnlyDictionary<string, ILlmProvider> _providers;

    public ProviderRegistry(IEnumerable<ILlmProvider> providers)
    {
        _providers = providers.ToDictionary(p => p.ProviderName, StringComparer.OrdinalIgnoreCase);
    }

    public ILlmProvider? GetByName(string providerName) =>
        _providers.TryGetValue(providerName, out var provider) ? provider : null;

    public IReadOnlyList<ILlmProvider> GetAll() => _providers.Values.ToList();
}
