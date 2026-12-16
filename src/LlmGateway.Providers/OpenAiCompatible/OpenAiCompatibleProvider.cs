using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using Microsoft.Extensions.Logging;

namespace LlmGateway.Providers.OpenAiCompatible;

/// <summary>
/// Adapter for any server exposing the OpenAI /v1/chat/completions,
/// /v1/models and /v1/embeddings wire format: LM Studio, vLLM, LocalAI,
/// llama.cpp servers, OpenAI itself, and OpenAI-compatible cloud gateways.
/// </summary>
public class OpenAiCompatibleProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected readonly HttpClient Http;
    protected readonly OpenAiCompatibleOptions Options;
    protected readonly ILogger Logger;

    public string ProviderName => Options.Name;

    public virtual ProviderCapabilities Capabilities => new()
    {
        Chat = true,
        Streaming = Options.SupportsStreaming,
        Embeddings = Options.SupportsEmbeddings,
        ToolCalling = Options.SupportsToolCalling,
        UsageReporting = true,
    };

    public OpenAiCompatibleProvider(HttpClient httpClient, OpenAiCompatibleOptions options, ILogger logger)
    {
        Http = httpClient;
        Options = options;
        Logger = logger;

        if (Http.BaseAddress is null)
        {
            Http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        }

        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            Http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", options.ApiKey);
        }
    }

    public virtual async Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await Http.GetFromJsonAsync<OaiModelsResponse>("models", JsonOptions, cancellationToken);
            if (response is null) return Array.Empty<LlmModelInfo>();

            return response.Data.Select(m => new LlmModelInfo
            {
                Id = m.Id,
                Provider = ProviderName,
                OwnedBy = m.OwnedBy,
                Created = m.Created is long c ? DateTimeOffset.FromUnixTimeSeconds(c) : null,
                Capabilities = Capabilities,
            }).ToList();
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Failed to list models from provider {Provider}", ProviderName);
            return Array.Empty<LlmModelInfo>();
        }
    }

    public virtual async Task<LlmChatResponse> ChatAsync(LlmChatRequest request, CancellationToken cancellationToken = default)
    {
        var oaiRequest = BuildRequest(request, stream: false);

        using var httpResponse = await Http.PostAsJsonAsync("chat/completions", oaiRequest, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        var body = await httpResponse.Content.ReadFromJsonAsync<OaiChatResponse>(JsonOptions, cancellationToken)
                   ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned an empty chat response.");

        var choice = body.Choices.FirstOrDefault()
                     ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned no choices.");

        return new LlmChatResponse
        {
            Id = body.Id ?? Guid.NewGuid().ToString("n"),
            Model = body.Model ?? request.Model,
            Provider = ProviderName,
            FinishReason = choice.FinishReason ?? "stop",
            Message = ToCanonicalMessage(choice.Message),
            Usage = body.Usage is null ? null : new LlmUsage
            {
                PromptTokens = body.Usage.PromptTokens,
                CompletionTokens = body.Usage.CompletionTokens,
                TotalTokens = body.Usage.TotalTokens,
            },
        };
    }

    public virtual async IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(
        LlmChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var oaiRequest = BuildRequest(request, stream: true);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
        {
            Content = JsonContent.Create(oaiRequest, options: JsonOptions),
        };

        using var httpResponse = await Http.SendAsync(
            httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        await using var stream = await httpResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var id = Guid.NewGuid().ToString("n");
        string? modelSeen = null;

        string? line;
        while (!cancellationToken.IsCancellationRequested && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;

            var payload = line["data:".Length..].Trim();
            if (payload == "[DONE]")
            {
                yield return new LlmChatChunk
                {
                    Id = id,
                    Model = modelSeen ?? request.Model,
                    Provider = ProviderName,
                    IsFinal = true,
                    FinishReason = "stop",
                };
                yield break;
            }

            OaiChatResponse? chunk;
            try
            {
                chunk = JsonSerializer.Deserialize<OaiChatResponse>(payload, JsonOptions);
            }
            catch (JsonException ex)
            {
                Logger.LogWarning(ex, "Skipping malformed stream chunk from {Provider}", ProviderName);
                continue;
            }

            if (chunk is null) continue;
            modelSeen ??= chunk.Model;

            var choice = chunk.Choices.FirstOrDefault();
            var delta = choice?.Delta;

            yield return new LlmChatChunk
            {
                Id = chunk.Id ?? id,
                Model = chunk.Model ?? request.Model,
                Provider = ProviderName,
                DeltaContent = delta?.Content,
                DeltaToolCalls = delta?.ToolCalls?.Select(ToCanonicalToolCall).ToList(),
                FinishReason = choice?.FinishReason,
                IsFinal = choice?.FinishReason is not null,
                Usage = chunk.Usage is null ? null : new LlmUsage
                {
                    PromptTokens = chunk.Usage.PromptTokens,
                    CompletionTokens = chunk.Usage.CompletionTokens,
                    TotalTokens = chunk.Usage.TotalTokens,
                },
            };
        }
    }

    public virtual async Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(
        LlmEmbeddingRequest request, CancellationToken cancellationToken = default)
    {
        var oaiRequest = new OaiEmbeddingRequest { Model = request.Model, Input = request.Input.ToList() };

        using var httpResponse = await Http.PostAsJsonAsync("embeddings", oaiRequest, JsonOptions, cancellationToken);
        await EnsureSuccessAsync(httpResponse, cancellationToken);

        var body = await httpResponse.Content.ReadFromJsonAsync<OaiEmbeddingResponse>(JsonOptions, cancellationToken)
                   ?? throw new InvalidOperationException($"Provider '{ProviderName}' returned an empty embeddings response.");

        return new LlmEmbeddingResponse
        {
            Model = body.Model ?? request.Model,
            Provider = ProviderName,
            Embeddings = body.Data.OrderBy(d => d.Index).Select(d => (IReadOnlyList<float>)d.Embedding).ToList(),
            Usage = body.Usage is null ? null : new LlmUsage
            {
                PromptTokens = body.Usage.PromptTokens,
                CompletionTokens = body.Usage.CompletionTokens,
                TotalTokens = body.Usage.TotalTokens,
            },
        };
    }

    public virtual async Task<LlmHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await Http.GetAsync("models", cancellationToken);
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
            return new LlmHealthResult
            {
                Provider = ProviderName,
                IsHealthy = false,
                Message = ex.Message,
                Latency = sw.Elapsed,
            };
        }
    }

    // private protected: overridable by subclasses in this assembly only (none currently
    // override it), while keeping OaiChatRequest itself internal — the plan's "don't leak
    // provider DTOs" rule means this signature must never be more accessible than `internal`.
    private protected virtual OaiChatRequest BuildRequest(LlmChatRequest request, bool stream) => new()
    {
        Model = request.Model,
        Messages = request.Messages.Select(ToWireMessage).ToList(),
        Temperature = request.Temperature,
        TopP = request.TopP,
        MaxTokens = request.MaxTokens,
        Stop = request.Stop?.ToList(),
        Stream = stream,
        Tools = request.Tools?.Select(ToWireTool).ToList(),
        ToolChoice = ToWireToolChoice(request.ToolChoice),
        ResponseFormat = request.ResponseFormat is "json_object"
            ? new { type = "json_object" }
            : null,
    };

    private static OaiMessage ToWireMessage(LlmMessage m) => new()
    {
        Role = m.Role,
        Content = m.Content,
        Name = m.Name,
        ToolCallId = m.ToolCallId,
        ToolCalls = m.ToolCalls?.Select(tc => new OaiToolCall
        {
            Id = tc.Id,
            Function = new OaiFunctionCall { Name = tc.Name, Arguments = tc.ArgumentsJson },
        }).ToList(),
    };

    private static OaiTool ToWireTool(LlmToolDefinition t) => new()
    {
        Function = new OaiFunctionDef
        {
            Name = t.Name,
            Description = t.Description,
            Parameters = JsonSerializer.Deserialize<JsonElement>(t.ParametersSchemaJson),
        },
    };

    private static object? ToWireToolChoice(LlmToolChoice? choice)
    {
        if (choice is null) return null;
        return choice.Mode switch
        {
            "auto" => "auto",
            "none" => "none",
            "required" => "required",
            _ => new { type = "function", function = new { name = choice.ToolName } },
        };
    }

    private static LlmMessage ToCanonicalMessage(OaiMessage? m) => new()
    {
        Role = m?.Role ?? "assistant",
        Content = m?.Content,
        ToolCalls = m?.ToolCalls?.Select(ToCanonicalToolCall).ToList(),
    };

    private static LlmToolCall ToCanonicalToolCall(OaiToolCall tc) => new()
    {
        Id = tc.Id ?? Guid.NewGuid().ToString("n"),
        Name = tc.Function.Name ?? "",
        ArgumentsJson = tc.Function.Arguments ?? "{}",
        Index = tc.Index,
    };

    protected async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Logger.LogError(
            "Provider {Provider} returned {StatusCode}: {Body}",
            ProviderName, (int)response.StatusCode, body);

        throw new ProviderHttpException(ProviderName, (int)response.StatusCode, body);
    }
}

public sealed class ProviderHttpException : Exception
{
    public string Provider { get; }
    public int StatusCode { get; }

    public ProviderHttpException(string provider, int statusCode, string body)
        : base($"Provider '{provider}' returned HTTP {statusCode}: {Truncate(body)}")
    {
        Provider = provider;
        StatusCode = statusCode;
    }

    private static string Truncate(string s) => s.Length > 500 ? s[..500] + "…" : s;
}
