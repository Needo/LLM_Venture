using LlmGateway.Api.Dtos;
using LlmGateway.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LlmGateway.Api.Controllers;

[ApiController]
[Authorize]
public sealed class ModelsController : ControllerBase
{
    private readonly IProviderRegistry _providers;

    public ModelsController(IProviderRegistry providers) => _providers = providers;

    /// <summary>OpenAI-compatible model listing, aggregated across every enabled provider.</summary>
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

        return Ok(new ModelListResponseDto { Data = all });
    }
}
