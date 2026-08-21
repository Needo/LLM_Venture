using LlmGateway.Api.Auth;
using LlmGateway.Api.Dtos;
using LlmGateway.Contracts.Models;
using LlmGateway.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LlmGateway.Api.Controllers;

[ApiController]
[Authorize]
public sealed class EmbeddingsController : ControllerBase
{
    private readonly IProviderRegistry _providers;

    public EmbeddingsController(IProviderRegistry providers) => _providers = providers;

    [HttpPost("/v1/embeddings")]
    public async Task<ActionResult<EmbeddingResponseDto>> CreateAsync(
        [FromBody] EmbeddingRequestDto dto, CancellationToken cancellationToken)
    {
        var client = ClientContextFactory.FromPrincipal(User);
        if (!client.HasScope("llm.embeddings"))
        {
            throw new UnauthorizedAccessException("This API key does not have the required 'llm.embeddings' scope.");
        }

        if (string.IsNullOrWhiteSpace(dto.Provider))
        {
            throw new ArgumentException("Embeddings currently require an explicit `provider` field; alias-based routing for embeddings lands alongside RAG in Phase 3.");
        }

        var provider = _providers.GetByName(dto.Provider)
            ?? throw new ArgumentException($"Unknown provider '{dto.Provider}'.");

        var response = await provider.CreateEmbeddingsAsync(new LlmEmbeddingRequest
        {
            Model = dto.Model,
            Input = dto.Input,
        }, cancellationToken);

        return Ok(new EmbeddingResponseDto
        {
            Model = response.Model,
            Provider = response.Provider,
            Data = response.Embeddings.Select((e, i) => new EmbeddingDataDto { Index = i, Embedding = e }).ToList(),
            Usage = response.Usage is null ? null : new UsageDto
            {
                PromptTokens = response.Usage.PromptTokens,
                CompletionTokens = response.Usage.CompletionTokens,
                TotalTokens = response.Usage.TotalTokens,
            },
        });
    }
}
