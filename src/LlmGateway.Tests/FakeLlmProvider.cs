using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;

namespace LlmGateway.Tests;

/// <summary>Minimal in-memory ILlmProvider stand-in for router/controller tests.</summary>
public sealed class FakeLlmProvider : ILlmProvider
{
    public string ProviderName { get; }
    public ProviderCapabilities Capabilities { get; } = new() { Chat = true, Streaming = true };
    public List<LlmModelInfo> Models { get; } = new();

    public FakeLlmProvider(string name) => ProviderName = name;

    public Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LlmModelInfo>>(Models);

    public Task<LlmChatResponse> ChatAsync(LlmChatRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new LlmChatResponse
        {
            Id = "fake-1",
            Model = request.Model,
            Provider = ProviderName,
            FinishReason = "stop",
            Message = new LlmMessage { Role = "assistant", Content = "fake response" },
        });

    public async IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(
        LlmChatRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new LlmChatChunk { Id = "fake-1", Model = request.Model, Provider = ProviderName, DeltaContent = "fake", IsFinal = true, FinishReason = "stop" };
        await Task.CompletedTask;
    }

    public Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(LlmEmbeddingRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new LlmEmbeddingResponse { Model = request.Model, Provider = ProviderName, Embeddings = new List<IReadOnlyList<float>>() });

    public Task<LlmHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new LlmHealthResult { Provider = ProviderName, IsHealthy = true });
}
