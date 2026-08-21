using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using LlmGateway.Domain.Entities;
using LlmGateway.Infrastructure.Persistence;
using LlmGateway.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LlmGateway.Application.Routing;

/// <summary>
/// Resolves a client-facing model/alias request to a concrete provider + model.
///
/// Resolution order:
///   1. Explicit request.ProviderOverride (client named a provider directly).
///   2. "provider/model" syntax in request.Model.
///   3. Alias lookup: database ModelAliases first, then configuration Aliases.
///   4. Bare model id: try each enabled provider's advertised models; fall back
///      to RoutingOptions.DefaultProvider if configured.
///
/// A client flagged LocalOnly is never routed to a non-local provider type,
/// regardless of alias configuration — this is enforced last, unconditionally.
/// </summary>
public sealed class LlmRouter : ILlmRouter
{
    private readonly IProviderRegistry _providerRegistry;
    private readonly GatewayDbContext _db;
    private readonly RoutingOptions _options;
    private readonly ILogger<LlmRouter> _logger;

    public LlmRouter(
        IProviderRegistry providerRegistry,
        GatewayDbContext db,
        IOptions<RoutingOptions> options,
        ILogger<LlmRouter> logger)
    {
        _providerRegistry = providerRegistry;
        _db = db;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ProviderSelection> SelectAsync(
        LlmChatRequest request, ClientContext client, CancellationToken cancellationToken = default)
    {
        var (providerName, model) = await ResolveAsync(request, cancellationToken);

        await EnforceLocalOnlyAsync(providerName, client, cancellationToken);

        if (_providerRegistry.GetByName(providerName) is null)
        {
            throw new RoutingException($"Resolved provider '{providerName}' is not registered or not enabled.");
        }

        return new ProviderSelection { ProviderName = providerName, ResolvedModel = model };
    }

    private async Task<(string Provider, string Model)> ResolveAsync(LlmChatRequest request, CancellationToken ct)
    {
        // 1. Explicit provider override.
        if (!string.IsNullOrWhiteSpace(request.ProviderOverride))
        {
            return (request.ProviderOverride!, request.Model);
        }

        // 2. "provider/model" syntax, e.g. "ollama/llama3.1".
        var slashIndex = request.Model.IndexOf('/');
        if (slashIndex > 0)
        {
            var provider = request.Model[..slashIndex];
            var model = request.Model[(slashIndex + 1)..];
            if (_providerRegistry.GetByName(provider) is not null)
            {
                return (provider, model);
            }
        }

        // 3a. Database-stored alias.
        var dbAlias = await _db.ModelAliases
            .Where(a => a.Enabled && a.Alias == request.Model)
            .OrderBy(a => a.Priority)
            .FirstOrDefaultAsync(ct);

        if (dbAlias is not null)
        {
            return (dbAlias.ProviderName, dbAlias.ModelName);
        }

        // 3b. Configuration-defined alias.
        if (_options.Aliases.TryGetValue(request.Model, out var configAlias))
        {
            return (configAlias.Provider, configAlias.Model);
        }

        // 4. Bare model id — try to find a provider that actually reports it.
        foreach (var provider in _providerRegistry.GetAll())
        {
            var models = await provider.GetModelsAsync(ct);
            if (models.Any(m => string.Equals(m.Id, request.Model, StringComparison.OrdinalIgnoreCase)))
            {
                return (provider.ProviderName, request.Model);
            }
        }

        // 5. Fall back to the configured default provider, if any.
        if (!string.IsNullOrWhiteSpace(_options.DefaultProvider))
        {
            _logger.LogInformation(
                "No alias or provider match for model '{Model}'; falling back to default provider '{Provider}'.",
                request.Model, _options.DefaultProvider);
            return (_options.DefaultProvider!, request.Model);
        }

        throw new RoutingException($"Could not resolve a provider for model/alias '{request.Model}'.");
    }

    private async Task EnforceLocalOnlyAsync(string providerName, ClientContext client, CancellationToken ct)
    {
        if (!client.LocalOnly) return;

        var config = await _db.Providers
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Name == providerName, ct);

        var providerType = config?.ProviderType;
        var isLocal = providerType is not null &&
                      _options.LocalProviderTypes.Contains(providerType, StringComparer.OrdinalIgnoreCase);

        if (!isLocal)
        {
            throw new RoutingException(
                $"Client is restricted to local-only providers; '{providerName}' (type '{providerType ?? "unknown"}') is not local.");
        }
    }
}

public sealed class RoutingException : Exception
{
    public RoutingException(string message) : base(message)
    {
    }
}
