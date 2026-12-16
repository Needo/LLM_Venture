using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging;

namespace LlmGateway.Providers.Ollama;

/// <summary>
/// Adapter for a local Ollama server, using its native /api/chat,
/// /api/tags and /api/embed endpoints (NDJSON streaming, not SSE).
/// </summary>
public sealed class OllamaProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly OllamaOptions _options;
    private readonly ILogger<OllamaProvider> _logger;

    public string ProviderName => _options.Name;

    public ProviderCapabilities Capabilities => new()
    {
        Chat = true,
        Streaming = true,
        Embeddings = true,
        // Ollama's /api/chat accepts a "tools" array and returns message.tool_calls
        // (complete calls, no ids, arguments as a JSON object). Whether a given
        // model's chat template actually supports tools is model-dependent.
        ToolCalling = true,
        UsageReporting = true,
    };

    public OllamaProvider(HttpClient httpClient, OllamaOptions options, ILogger<OllamaProvider> logger)
    {
        _http = httpClient;
        _options = options;
        _logger = logger;

        if (_http.BaseAddress is null)
        {
            _http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        }
    }

    public async Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<OllamaTagsResponse>("api/tags", JsonOptions, cancellationToken);
            if (response is null) return Array.Empty<LlmModelInfo>();

            return response.Models.Select(m => new LlmModelInfo
            {
                Id = m.Name,
                Provider = ProviderName,
                Created = m.ModifiedAt,
                Capabilities = Capabilities,
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to list models from Ollama provider {Provider}", ProviderName);
            return Array.Empty<LlmModelInfo>();
        }
    }

    public async Task<LlmChatResponse> ChatAsync(LlmChatRequest request, CancellationToken cancellationToken = default)
    {
        var ollamaRequest = BuildRequest(request, stream: false);

        using var httpResponse = await _http.PostAsJsonAsync("api/chat", ollamaRequest, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        var body = await httpResponse.Content.ReadFromJsonAsync<OllamaChatResponseLine>(JsonOptions, cancellationToken)
                   ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned an empty chat response.");

        return new LlmChatResponse
        {
            Id = Guid.NewGuid().ToString("n"),
            Model = body.Model ?? request.Model,
            Provider = ProviderName,
            FinishReason = body.DoneReason ?? "stop",
            Message = new LlmMessage
            {
                Role = "assistant",
                Content = body.Message?.Content,
                ToolCalls = MapToolCalls(body.Message?.ToolCalls),
            },
            Usage = new LlmUsage
            {
                PromptTokens = body.PromptEvalCount ?? 0,
                CompletionTokens = body.EvalCount ?? 0,
                TotalTokens = (body.PromptEvalCount ?? 0) + (body.EvalCount ?? 0),
            },
        };
    }

    public async IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(
        LlmChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var ollamaRequest = BuildRequest(request, stream: true);
        var id = Guid.NewGuid().ToString("n");

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(ollamaRequest, options: JsonOptions),
        };

        using var httpResponse = await _http.SendAsync(
            httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        await using var stream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? line;
        while (!cancellationToken.IsCancellationRequested && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            OllamaChatResponseLine? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<OllamaChatResponseLine>(line, JsonOptions);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Skipping malformed NDJSON line from {Provider}", ProviderName);
                continue;
            }

            if (parsed is null) continue;

            yield return new LlmChatChunk
            {
                Id = id,
                Model = parsed.Model ?? request.Model,
                Provider = ProviderName,
                DeltaContent = parsed.Message?.Content,
                DeltaToolCalls = MapToolCalls(parsed.Message?.ToolCalls),
                IsFinal = parsed.Done,
                FinishReason = parsed.Done ? (parsed.DoneReason ?? "stop") : null,
                Usage = parsed.Done ? new LlmUsage
                {
                    PromptTokens = parsed.PromptEvalCount ?? 0,
                    CompletionTokens = parsed.EvalCount ?? 0,
                    TotalTokens = (parsed.PromptEvalCount ?? 0) + (parsed.EvalCount ?? 0),
                } : null,
            };

            if (parsed.Done) yield break;
        }
    }

    public async Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(
        LlmEmbeddingRequest request, CancellationToken cancellationToken = default)
    {
        var ollamaRequest = new OllamaEmbeddingsRequest { Model = request.Model, Input = request.Input.ToList() };

        using var httpResponse = await _http.PostAsJsonAsync("api/embed", ollamaRequest, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        var body = await httpResponse.Content.ReadFromJsonAsync<OllamaEmbeddingsResponse>(JsonOptions, cancellationToken)
                   ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned an empty embeddings response.");

        return new LlmEmbeddingResponse
        {
            Model = request.Model,
            Provider = ProviderName,
            Embeddings = body.Embeddings.Select(e => (IReadOnlyList<float>)e).ToList(),
        };
    }

    public async Task<LlmHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await _http.GetAsync("api/tags", cancellationToken);
            sw.Stop();
            return new LlmHealthResult
            {
                Provider = ProviderName,
                IsHealthy = response.IsSuccessStatusCode,
                Message = response.IsSuccessStatusCode ? null : $"HTTP {(int)response.StatusCode}",
                Latency = sw.Elapsed,
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new LlmHealthResult { Provider = ProviderName, IsHealthy = false, Message = ex.Message, Latency = sw.Elapsed };
        }
    }

    private static OllamaChatRequest BuildRequest(LlmChatRequest request, bool stream) => new()
    {
        Model = request.Model,
        Stream = stream,
        Messages = request.Messages.Select(m => new OllamaMessage { Role = m.Role, Content = m.Content }).ToList(),
        Options = new OllamaRequestOptions
        {
            Temperature = request.Temperature,
            TopP = request.TopP,
            NumPredict = request.MaxTokens,
            Stop = request.Stop?.ToList(),
        },
        Tools = request.Tools?.Select(t => new OllamaTool
        {
            Function = new OllamaToolFunctionDef
            {
                Name = t.Name,
                Description = t.Description,
                Parameters = string.IsNullOrWhiteSpace(t.ParametersSchemaJson)
                    ? null
                    : JsonSerializer.Deserialize<JsonElement>(t.ParametersSchemaJson),
            },
        }).ToList(),
    };

    /// <summary>
    /// Ollama delivers complete tool calls without ids and with arguments as a JSON
    /// object (not a string). Synthesize ids and positional indexes so canonical
    /// consumers see the same shape they get from OpenAI-style providers.
    /// </summary>
    private static IReadOnlyList<LlmToolCall>? MapToolCalls(List<OllamaToolCall>? toolCalls)
    {
        if (toolCalls is null || toolCalls.Count == 0) return null;

        var result = new List<LlmToolCall>(toolCalls.Count);
        for (var i = 0; i < toolCalls.Count; i++)
        {
            var arguments = toolCalls[i].Function.Arguments;
            result.Add(new LlmToolCall
            {
                Id = Guid.NewGuid().ToString("n"),
                Name = toolCalls[i].Function.Name ?? "",
                ArgumentsJson = arguments.HasValue && arguments.Value.ValueKind != JsonValueKind.Undefined
                    ? arguments.Value.GetRawText()
                    : "{}",
                Index = i,
            });
        }
        return result;
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        _logger.LogError("Ollama provider {Provider} returned {StatusCode}: {Body}", ProviderName, (int)response.StatusCode, body);
        throw new ProviderHttpException(ProviderName, (int)response.StatusCode, body);
    }
}
