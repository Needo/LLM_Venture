using LlmGateway.Domain.Entities;
using LlmGateway.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace LlmGateway.Application.Usage;

/// <summary>
/// Persists usage records. Failures here are logged but never allowed to
/// fail the client-facing request — usage logging is best-effort.
/// </summary>
public sealed class UsageLogger : IUsageLogger
{
    private readonly GatewayDbContext _db;
    private readonly ILogger<UsageLogger> _logger;

    public UsageLogger(GatewayDbContext db, ILogger<UsageLogger> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task LogAsync(UsageRecord record, CancellationToken cancellationToken = default)
    {
        try
        {
            _db.UsageRecords.Add(record);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist usage record {RequestId}", record.RequestId);
        }
    }
}
