using LlmGateway.Domain.Entities;

namespace LlmGateway.Application.Usage;

public interface IUsageLogger
{
    Task LogAsync(UsageRecord record, CancellationToken cancellationToken = default);
}
