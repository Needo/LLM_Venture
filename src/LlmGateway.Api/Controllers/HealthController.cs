using LlmGateway.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LlmGateway.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class HealthController : ControllerBase
{
    private readonly IProviderRegistry _providers;

    public HealthController(IProviderRegistry providers) => _providers = providers;

    /// <summary>Unauthenticated liveness/summary endpoint for dashboards and smoke tests.</summary>
    [HttpGet("health")]
    [AllowAnonymous]
    public async Task<IActionResult> HealthAsync(CancellationToken cancellationToken)
    {
        var results = await Task.WhenAll(_providers.GetAll().Select(p => p.CheckHealthAsync(cancellationToken)));
        var allHealthy = results.All(r => r.IsHealthy);

        return Ok(new
        {
            status = allHealthy ? "healthy" : "degraded",
            providers = results.Select(r => new { r.Provider, r.IsHealthy, r.Message, latencyMs = r.Latency?.TotalMilliseconds }),
        });
    }

    /// <summary>Lists configured providers and their advertised capabilities (no secrets).</summary>
    [HttpGet("providers")]
    [Authorize]
    public IActionResult Providers()
    {
        var providers = _providers.GetAll().Select(p => new
        {
            name = p.ProviderName,
            capabilities = p.Capabilities,
        });
        return Ok(providers);
    }
}
