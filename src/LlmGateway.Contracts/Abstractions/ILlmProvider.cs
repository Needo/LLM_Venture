using LlmGateway.Contracts.Models;

namespace LlmGateway.Contracts.Abstractions;

/// <summary>
/// Provider-independent contract every LLM backend adapter must implement.
/// No provider-specific DTOs may cross this boundary.
/// </summary>
public interface ILlmProvider
{
    /// <summary>Stable logical name, e.g. "ollama", "openai", "lmstudio", "local-lmstudio".</summary>
    string ProviderName { get; }

    ProviderCapabilities Capabilities { get; }

    Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default);

    Task<LlmChatResponse> ChatAsync(LlmChatRequest request, CancellationToken cancellationToken = default);

    IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(LlmChatRequest request, CancellationToken cancellationToken = default);

    Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(LlmEmbeddingRequest request, CancellationToken cancellationToken = default);

    Task<LlmHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default);
}
