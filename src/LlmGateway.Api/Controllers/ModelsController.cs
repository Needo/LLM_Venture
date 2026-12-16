using LlmGateway.Api.Dtos;
using LlmGateway.Application.Routing;
using LlmGateway.Infrastructure.Persistence;
using LlmGateway.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LlmGateway.Api.Controllers;

[ApiController]
[Authorize]
public sealed class ModelsController : ControllerBase
{
    private readonly IProviderRegistry _providers;
    private readonly IOptions<RoutingOptions> _routing;
    private readonly GatewayDbContext _db;

    public ModelsController(
        IProviderRegistry providers,
        IOptions<RoutingOptions> routing,
        GatewayDbContext db)
    {
        _providers = providers;
        _routing = routing;
        _db = db;
    }

    /// <summary>
    /// OpenAI-compatible model listing, aggregated across every enabled provider.
    /// Routing aliases (database-managed first, then configuration) are listed as
    /// first-class model ids with owned_by "gateway-routing", so clients such as
    /// DSH model discovery and Cline can use "auto"/"local-fast"/… directly —
    /// the router resolves them exactly like a model string in chat requests.
    /// </summary>
    [HttpGet("/v1/models")]
    [HttpGet("/api/models")]
    public async Task<ActionResult<ModelListResponseDto>> ListAsync(CancellationToken cancellationToken)
    {
        var all = new List<ModelDto>();

        foreach (var provider in _providers.GetAll())
        {
            var models = await provider.GetModelsAsync(cancellationToken);
            all.AddRange(models.Select(m => new ModelDto
            {
                Id = m.Id,
                OwnedBy = m.OwnedBy ?? m.Provider,
                Provider = m.Provider,
            }));
        }

        // Database-managed aliases take priority (the router checks them first).
        var dbAliases = await _db.ModelAliases
            .Where(a => a.Enabled)
            .OrderBy(a => a.Priority)
            .Select(a => new { a.Alias, a.ProviderName })
            .ToListAsync(cancellationToken);

        foreach (var entry in dbAliases)
        {
            all.Add(new ModelDto { Id = entry.Alias, OwnedBy = "gateway-routing", Provider = entry.ProviderName });
        }

        foreach (var entry in _routing.Value.Aliases)
        {
            if (all.Any(m => m.Id == entry.Key)) continue; // DB alias already listed
            all.Add(new ModelDto { Id = entry.Key, OwnedBy = "gateway-routing", Provider = entry.Value.Provider });
        }

        return Ok(new ModelListResponseDto { Data = all });
    }
}
