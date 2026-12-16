using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging;

namespace LlmGateway.Providers.Anthropic;

/// <summary>
/// Adapter for Anthropic's Messages API. Canonical roles map as:
/// system -&gt; top-level "system" string, user/assistant pass through,
/// tool -&gt; a user-turn "tool_result" content block keyed by ToolCallId.
/// Anthropic requires strictly alternating user/assistant turns, so adjacent
/// canonical messages that resolve to the same wire role are merged.
/// </summary>
public sealed class AnthropicProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly AnthropicOptions _options;
    private readonly ILogger<AnthropicProvider> _logger;

    public string ProviderName => _options.Name;

    public ProviderCapabilities Capabilities => new()
    {
        Chat = true,
        Streaming = true,
        Embeddings = false,
        ToolCalling = true,
        Vision = true,
        JsonMode = false,
        UsageReporting = true,
    };

    public AnthropicProvider(HttpClient httpClient, AnthropicOptions options, ILogger<AnthropicProvider> logger)
    {
        _http = httpClient;
        _options = options;
        _logger = logger;

        if (_http.BaseAddress is null)
        {
            _http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        }

        _http.DefaultRequestHeaders.Remove("anthropic-version");
        _http.DefaultRequestHeaders.Add("anthropic-version", options.ApiVersion);

        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            _http.DefaultRequestHeaders.Remove("x-api-key");
            _http.DefaultRequestHeaders.Add("x-api-key", options.ApiKey);
        }
    }

    public async Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<AnthropicModelsResponse>("v1/models", JsonOptions, cancellationToken);
            if (response is null) return Array.Empty<LlmModelInfo>();

            return response.Data.Select(m => new LlmModelInfo
            {
                Id = m.Id,
                Provider = ProviderName,
                OwnedBy = "anthropic",
                Capabilities = Capabilities,
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to list models from Anthropic provider {Provider}", ProviderName);
            return Array.Empty<LlmModelInfo>();
        }
    }

    public async Task<LlmChatResponse> ChatAsync(LlmChatRequest request, CancellationToken cancellationToken = default)
    {
        var anthropicRequest = BuildRequest(request, stream: false);

        using var httpResponse = await _http.PostAsJsonAsync("v1/messages", anthropicRequest, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        var body = await httpResponse.Content.ReadFromJsonAsync<AnthropicMessagesResponse>(JsonOptions, cancellationToken)
                   ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned an empty chat response.");

        return new LlmChatResponse
        {
            Id = body.Id ?? Guid.NewGuid().ToString("n"),
            Model = body.Model ?? request.Model,
            Provider = ProviderName,
            FinishReason = NormalizeFinishReason(body.StopReason),
            Message = ToCanonicalMessage(body.Content),
            Usage = body.Usage is null ? null : new LlmUsage
            {
                PromptTokens = body.Usage.InputTokens,
                CompletionTokens = body.Usage.OutputTokens,
                TotalTokens = body.Usage.InputTokens + body.Usage.OutputTokens,
            },
        };
    }

    public async IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(
        LlmChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var anthropicRequest = BuildRequest(request, stream: true);
        var id = Guid.NewGuid().ToString("n");
        var model = request.Model;

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
        {
            Content = JsonContent.Create(anthropicRequest, options: JsonOptions),
        };

        using var httpResponse = await _http.SendAsync(
            httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        await using var stream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? currentEvent = null;
        var promptTokens = 0;
        // index -> (id, name, accumulated argument fragments) for streamed tool_use blocks
        var toolCallBlocks = new Dictionary<int, (string Id, string Name, StringBuilder Args)>();

        string? line;
        while (!cancellationToken.IsCancellationRequested && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                currentEvent = line["event:".Length..].Trim();
                continue;
            }

            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line["data:".Length..].Trim();
            if (string.IsNullOrEmpty(payload)) continue;

            AnthropicStreamEvent? evt;
            try
            {
                evt = JsonSerializer.Deserialize<AnthropicStreamEvent>(payload, JsonOptions);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Skipping malformed SSE chunk from {Provider}", ProviderName);
                continue;
            }

            if (evt is null) continue;

            switch (currentEvent ?? evt.Type)
            {
                case "message_start":
                    model = evt.Message?.Model ?? model;
                    promptTokens = evt.Message?.Usage?.InputTokens ?? 0;
                    break;

                case "content_block_delta" when evt.Delta?.Type == "text_delta":
                    yield return new LlmChatChunk
                    {
                        Id = id,
                        Model = model,
                        Provider = ProviderName,
                        DeltaContent = evt.Delta.Text,
                    };
                    break;

                case "content_block_start" when evt.ContentBlock is { Type: "tool_use" } block:
                    var startIdx = evt.Index ?? 0;
                    toolCallBlocks[startIdx] = (block.Id ?? "", block.Name ?? "", new StringBuilder());
                    yield return new LlmChatChunk
                    {
                        Id = id,
                        Model = model,
                        Provider = ProviderName,
                        DeltaToolCalls = new[]
                        {
                            new LlmToolCall { Id = block.Id ?? "", Name = block.Name ?? "", ArgumentsJson = "", Index = startIdx },
                        },
                    };
                    break;

                case "content_block_delta" when evt.Delta?.Type == "input_json_delta":
                    var fragIdx = evt.Index ?? 0;
                    if (toolCallBlocks.TryGetValue(fragIdx, out var accumulated))
                    {
                        var fragment = evt.Delta.PartialJson ?? "";
                        accumulated.Args.Append(fragment);
                        yield return new LlmChatChunk
                        {
                            Id = id,
                            Model = model,
                            Provider = ProviderName,
                            DeltaToolCalls = new[]
                            {
                                new LlmToolCall { Id = accumulated.Id, Name = accumulated.Name, ArgumentsJson = fragment, Index = fragIdx },
                            },
                        };
                    }
                    break;

                case "message_delta":
                    var outputTokens = evt.Usage?.OutputTokens ?? 0;
                    yield return new LlmChatChunk
                    {
                        Id = id,
                        Model = model,
                        Provider = ProviderName,
                        IsFinal = true,
                        FinishReason = NormalizeFinishReason(evt.Delta?.StopReason),
                        Usage = new LlmUsage
                        {
                            PromptTokens = promptTokens,
                            CompletionTokens = outputTokens,
                            TotalTokens = promptTokens + outputTokens,
                        },
                    };
                    yield break;

                case "message_stop":
                    yield break;
            }
        }
    }

    public Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(
        LlmEmbeddingRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"Provider '{ProviderName}' (Anthropic) does not offer an embeddings API. " +
            "Route embedding requests to a different provider.");

    public async Task<LlmHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await _http.GetAsync("v1/models", cancellationToken);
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

    private AnthropicMessagesRequest BuildRequest(LlmChatRequest request, bool stream)
    {
        var systemText = string.Join("\n\n", request.Messages.Where(m => m.Role == "system").Select(m => m.Content ?? ""));

        var merged = new List<AnthropicMessage>();
        foreach (var m in request.Messages.Where(m => m.Role != "system"))
        {
            var wireRole = m.Role == "assistant" ? "assistant" : "user";
            var blocks = ToContentBlocks(m);

            if (merged.Count > 0 && merged[^1].Role == wireRole)
            {
                merged[^1].Content.AddRange(blocks);
            }
            else
            {
                merged.Add(new AnthropicMessage { Role = wireRole, Content = blocks });
            }
        }

        return new AnthropicMessagesRequest
        {
            Model = request.Model,
            MaxTokens = request.MaxTokens ?? _options.DefaultMaxTokens,
            Messages = merged,
            System = string.IsNullOrWhiteSpace(systemText) ? null : systemText,
            Temperature = request.Temperature,
            TopP = request.TopP,
            StopSequences = request.Stop?.ToList(),
            Stream = stream,
            Tools = request.Tools is null || request.Tools.Count == 0
                ? null
                : request.Tools.Select(t => new AnthropicTool
                {
                    Name = t.Name,
                    Description = t.Description,
                    InputSchema = JsonSerializer.Deserialize<JsonElement>(t.ParametersSchemaJson),
                }).ToList(),
        };
    }

    private static List<AnthropicContentBlock> ToContentBlocks(LlmMessage m)
    {
        var blocks = new List<AnthropicContentBlock>();

        if (m.Role == "tool")
        {
            blocks.Add(new AnthropicContentBlock
            {
                Type = "tool_result",
                ToolUseId = m.ToolCallId ?? "",
                ResultContent = m.Content ?? "",
            });
            return blocks;
        }

        if (!string.IsNullOrEmpty(m.Content))
        {
            blocks.Add(new AnthropicContentBlock { Type = "text", Text = m.Content });
        }

        if (m.ToolCalls is not null)
        {
            blocks.AddRange(m.ToolCalls.Select(tc => new AnthropicContentBlock
            {
                Type = "tool_use",
                Id = tc.Id,
                Name = tc.Name,
                Input = JsonSerializer.Deserialize<JsonElement>(tc.ArgumentsJson),
            }));
        }

        return blocks;
    }

    private static LlmMessage ToCanonicalMessage(List<AnthropicContentBlock> blocks)
    {
        var text = string.Concat(blocks.Where(b => b.Type == "text").Select(b => b.Text));
        var toolCalls = blocks
            .Where(b => b.Type == "tool_use")
            .Select(b => new LlmToolCall
            {
                Id = b.Id ?? Guid.NewGuid().ToString("n"),
                Name = b.Name ?? "",
                ArgumentsJson = b.Input?.GetRawText() ?? "{}",
            })
            .ToList();

        return new LlmMessage
        {
            Role = "assistant",
            Content = string.IsNullOrEmpty(text) ? null : text,
            ToolCalls = toolCalls.Count > 0 ? toolCalls : null,
        };
    }

    private static string NormalizeFinishReason(string? anthropicReason) => anthropicReason switch
    {
        "end_turn" or "stop_sequence" => "stop",
        "max_tokens" => "length",
        "tool_use" => "tool_calls",
        null => "stop",
        _ => anthropicReason,
    };

    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        _logger.LogError("Anthropic provider {Provider} returned {StatusCode}: {Body}", ProviderName, (int)response.StatusCode, body);
        throw new ProviderHttpException(ProviderName, (int)response.StatusCode, body);
    }
}
