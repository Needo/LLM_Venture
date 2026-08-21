using LlmGateway.Contracts.Models;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging;

namespace LlmGateway.Providers.OpenAi;

/// <summary>
/// OpenAI's own cloud API is wire-compatible with the generic adapter,
/// so this is a thin specialization that just fixes the base URL and
/// advertises OpenAI's actual capabilities (vision, JSON mode, etc).
/// </summary>
public sealed class OpenAiProvider : OpenAiCompatibleProvider
{
    public const string DefaultBaseUrl = "https://api.openai.com/v1";

    public OpenAiProvider(HttpClient httpClient, OpenAiCompatibleOptions options, ILogger<OpenAiProvider> logger)
        : base(httpClient, options, logger)
    {
    }

    public override ProviderCapabilities Capabilities => new()
    {
        Chat = true,
        Streaming = true,
        Embeddings = true,
        ToolCalling = true,
        Vision = true,
        JsonMode = true,
        UsageReporting = true,
    };
}
