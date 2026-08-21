using LlmGateway.Contracts.Models;

namespace LlmGateway.Contracts.Abstractions;

public interface ILlmRouter
{
    Task<ProviderSelection> SelectAsync(
        LlmChatRequest request,
        ClientContext client,
        CancellationToken cancellationToken = default);
}
