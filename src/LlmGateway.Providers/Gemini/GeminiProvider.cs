using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging;

namespace LlmGateway.Providers.Gemini;

/// <summary>
/// Adapter for Google's Gemini API (generateContent / streamGenerateContent).
/// Canonical roles map as: system -&gt; systemInstruction, user -&gt; user,
/// assistant -&gt; model, tool -&gt; user (wrapped as a functionResponse part).
/// </summary>
public sealed class GeminiProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly GeminiOptions _options;
    private readonly ILogger<GeminiProvider> _logger;

    public string ProviderName => _options.Name;

    public ProviderCapabilities Capabilities => new()
    {
        Chat = true,
        Streaming = true,
        Embeddings = true,
        ToolCalling = true,
        Vision = true,
        JsonMode = true,
        UsageReporting = true,
    };

    public GeminiProvider(HttpClient httpClient, GeminiOptions options, ILogger<GeminiProvider> logger)
    {
        _http = httpClient;
        _options = options;
        _logger = logger;

        if (_http.BaseAddress is null)
        {
            _http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        }

        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            _http.DefaultRequestHeaders.Remove("x-goog-api-key");
            _http.DefaultRequestHeaders.Add("x-goog-api-key", options.ApiKey);
        }
    }

    public async Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<GeminiModelsResponse>("models", JsonOptions, cancellationToken);
            if (response is null) return Array.Empty<LlmModelInfo>();

            return response.Models.Select(m => new LlmModelInfo
            {
                Id = StripModelsPrefix(m.Name),
                Provider = ProviderName,
                OwnedBy = "google",
                Capabilities = Capabilities,
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to list models from Gemini provider {Provider}", ProviderName);
            return Array.Empty<LlmModelInfo>();
        }
    }

    public async Task<LlmChatResponse> ChatAsync(LlmChatRequest request, CancellationToken cancellationToken = default)
    {
        var geminiRequest = BuildRequest(request);
        var path = $"models/{StripModelsPrefix(request.Model)}:generateContent";

        using var httpResponse = await _http.PostAsJsonAsync(path, geminiRequest, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        var body = await httpResponse.Content.ReadFromJsonAsync<GeminiGenerateResponse>(JsonOptions, cancellationToken)
                   ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned an empty chat response.");

        var candidate = body.Candidates.FirstOrDefault()
                        ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned no candidates.");

        return new LlmChatResponse
        {
            Id = Guid.NewGuid().ToString("n"),
            Model = body.ModelVersion ?? request.Model,
            Provider = ProviderName,
            FinishReason = NormalizeFinishReason(candidate.FinishReason),
            Message = ToCanonicalMessage(candidate.Content),
            Usage = body.UsageMetadata is null ? null : new LlmUsage
            {
                PromptTokens = body.UsageMetadata.PromptTokenCount,
                CompletionTokens = body.UsageMetadata.CandidatesTokenCount,
                TotalTokens = body.UsageMetadata.TotalTokenCount,
            },
        };
    }

    public async IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(
        LlmChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var geminiRequest = BuildRequest(request);
        var path = $"models/{StripModelsPrefix(request.Model)}:streamGenerateContent?alt=sse";
        var id = Guid.NewGuid().ToString("n");

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(geminiRequest, options: JsonOptions),
        };

        using var httpResponse = await _http.SendAsync(
            httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        await using var stream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? line;
        while (!cancellationToken.IsCancellationRequested && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal)) continue;

            var payload = line["data:".Length..].Trim();

            GeminiGenerateResponse? chunk;
            try
            {
                chunk = JsonSerializer.Deserialize<GeminiGenerateResponse>(payload, JsonOptions);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Skipping malformed SSE chunk from {Provider}", ProviderName);
                continue;
            }

            if (chunk is null) continue;

            var candidate = chunk.Candidates.FirstOrDefault();
            var parts = candidate?.Content?.Parts;
            var text = parts?.FirstOrDefault(p => p.Text is not null)?.Text;
            var toolCalls = MapFunctionCallParts(parts);
            var isFinal = candidate?.FinishReason is not null;

            yield return new LlmChatChunk
            {
                Id = id,
                Model = chunk.ModelVersion ?? request.Model,
                Provider = ProviderName,
                DeltaContent = text,
                DeltaToolCalls = toolCalls,
                IsFinal = isFinal,
                FinishReason = isFinal ? NormalizeFinishReason(candidate!.FinishReason) : null,
                Usage = chunk.UsageMetadata is null ? null : new LlmUsage
                {
                    PromptTokens = chunk.UsageMetadata.PromptTokenCount,
                    CompletionTokens = chunk.UsageMetadata.CandidatesTokenCount,
                    TotalTokens = chunk.UsageMetadata.TotalTokenCount,
                },
            };

            if (isFinal) yield break;
        }
    }

    public async Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(
        LlmEmbeddingRequest request, CancellationToken cancellationToken = default)
    {
        var modelId = StripModelsPrefix(request.Model);
        var embeddings = new List<IReadOnlyList<float>>();

        // Gemini's embedContent takes one piece of content per call; batchEmbedContents
        // exists but has a different request shape — keep this simple and sequential
        // for Phase 2, matching the plan's "don't over-engineer the first version" rule.
        foreach (var input in request.Input)
        {
            var embedRequest = new GeminiEmbedRequest
            {
                Model = $"models/{modelId}",
                Content = new GeminiContent { Parts = new List<GeminiPart> { new() { Text = input } } },
            };

            using var httpResponse = await _http.PostAsJsonAsync(
                $"models/{modelId}:embedContent", embedRequest, JsonOptions, cancellationToken);
            await EnsureSuccessAsync(httpResponse, cancellationToken);

            var body = await httpResponse.Content.ReadFromJsonAsync<GeminiEmbedResponse>(JsonOptions, cancellationToken);
            embeddings.Add((IReadOnlyList<float>?)body?.Embedding?.Values ?? Array.Empty<float>());
        }

        return new LlmEmbeddingResponse { Model = request.Model, Provider = ProviderName, Embeddings = embeddings };
    }

    public async Task<LlmHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await _http.GetAsync("models", cancellationToken);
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

    private static GeminiGenerateRequest BuildRequest(LlmChatRequest request)
    {
        var systemText = string.Join("\n\n", request.Messages.Where(m => m.Role == "system").Select(m => m.Content ?? ""));

        var contents = request.Messages
            .Where(m => m.Role != "system")
            .Select(ToGeminiContent)
            .ToList();

        return new GeminiGenerateRequest
        {
            Contents = contents,
            SystemInstruction = string.IsNullOrWhiteSpace(systemText)
                ? null
                : new GeminiContent { Parts = new List<GeminiPart> { new() { Text = systemText } } },
            GenerationConfig = new GeminiGenerationConfig
            {
                Temperature = request.Temperature,
                TopP = request.TopP,
                MaxOutputTokens = request.MaxTokens,
                StopSequences = request.Stop?.ToList(),
                ResponseMimeType = request.ResponseFormat == "json_object" ? "application/json" : null,
            },
            Tools = request.Tools is null || request.Tools.Count == 0
                ? null
                : new List<GeminiTool>
                {
                    new()
                    {
                        FunctionDeclarations = request.Tools.Select(t => new GeminiFunctionDeclaration
                        {
                            Name = t.Name,
                            Description = t.Description,
                            Parameters = JsonSerializer.Deserialize<JsonElement>(t.ParametersSchemaJson),
                        }).ToList(),
                    },
                },
        };
    }

    private static GeminiContent ToGeminiContent(LlmMessage m)
    {
        if (m.Role == "tool")
        {
            return new GeminiContent
            {
                Role = "user",
                Parts = new List<GeminiPart>
                {
                    new()
                    {
                        FunctionResponse = new GeminiFunctionResponse
                        {
                            Name = m.Name ?? "unknown_tool",
                            Response = JsonSerializer.Deserialize<JsonElement>(
                                string.IsNullOrWhiteSpace(m.Content) ? "{}" : m.Content),
                        },
                    },
                },
            };
        }

        var role = m.Role == "assistant" ? "model" : "user";
        var parts = new List<GeminiPart>();

        if (!string.IsNullOrEmpty(m.Content))
        {
            parts.Add(new GeminiPart { Text = m.Content });
        }

        if (m.ToolCalls is not null)
        {
            parts.AddRange(m.ToolCalls.Select(tc => new GeminiPart
            {
                FunctionCall = new GeminiFunctionCall
                {
                    Name = tc.Name,
                    Args = JsonSerializer.Deserialize<JsonElement>(tc.ArgumentsJson),
                },
            }));
        }

        return new GeminiContent { Role = role, Parts = parts };
    }

    /// <summary>
    /// Gemini delivers function calls as complete parts without ids. Synthesize ids
    /// and positional indexes so canonical consumers see a consistent shape.
    /// </summary>
    private static IReadOnlyList<LlmToolCall>? MapFunctionCallParts(List<GeminiPart>? parts)
    {
        if (parts is null) return null;

        List<LlmToolCall>? result = null;
        foreach (var part in parts)
        {
            var fc = part.FunctionCall;
            if (fc is null) continue;

            result ??= new List<LlmToolCall>();
            // result.Count is evaluated before Add — it is the index this call will get.
            result.Add(new LlmToolCall
            {
                Id = Guid.NewGuid().ToString("n"),
                Name = fc.Name,
                ArgumentsJson = fc.Args.ValueKind != JsonValueKind.Undefined ? fc.Args.GetRawText() : "{}",
                Index = result.Count,
            });
        }
        return result;
    }

    private static LlmMessage ToCanonicalMessage(GeminiContent? content)
    {
        var text = content?.Parts.Where(p => p.Text is not null).Select(p => p.Text).FirstOrDefault();
        var toolCalls = content?.Parts
            .Where(p => p.FunctionCall is not null)
            .Select(p => new LlmToolCall
            {
                Id = Guid.NewGuid().ToString("n"),
                Name = p.FunctionCall!.Name,
                ArgumentsJson = p.FunctionCall.Args.GetRawText(),
            })
            .ToList();

        return new LlmMessage
        {
            Role = "assistant",
            Content = text,
            ToolCalls = toolCalls is { Count: > 0 } ? toolCalls : null,
        };
    }

    private static string NormalizeFinishReason(string? geminiReason) => geminiReason switch
    {
        "STOP" => "stop",
        "MAX_TOKENS" => "length",
        "SAFETY" or "RECITATION" or "BLOCKLIST" or "PROHIBITED_CONTENT" => "content_filter",
        null => "stop",
        _ => geminiReason.ToLowerInvariant(),
    };

    private static string StripModelsPrefix(string modelId) =>
        modelId.StartsWith("models/", StringComparison.Ordinal) ? modelId["models/".Length..] : modelId;

    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        _logger.LogError("Gemini provider {Provider} returned {StatusCode}: {Body}", ProviderName, (int)response.StatusCode, body);
        throw new ProviderHttpException(ProviderName, (int)response.StatusCode, body);
    }
}
