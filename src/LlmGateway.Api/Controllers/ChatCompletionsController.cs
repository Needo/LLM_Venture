using System.Diagnostics;
using System.Text.Json;
using LlmGateway.Api.Auth;
using LlmGateway.Api.Dtos;
using LlmGateway.Api.Middleware;
using LlmGateway.Application.Usage;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using LlmGateway.Domain.Entities;
using LlmGateway.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LlmGateway.Api.Controllers;

[ApiController]
[Authorize]
public sealed class ChatCompletionsController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ILlmRouter _router;
    private readonly IProviderRegistry _providers;
    private readonly IUsageLogger _usageLogger;
    private readonly ILogger<ChatCompletionsController> _logger;

    public ChatCompletionsController(
        ILlmRouter router,
        IProviderRegistry providers,
        IUsageLogger usageLogger,
        ILogger<ChatCompletionsController> logger)
    {
        _router = router;
        _providers = providers;
        _usageLogger = usageLogger;
        _logger = logger;
    }

    [HttpPost("/v1/chat/completions")]
    public async Task ChatAsync([FromBody] ChatCompletionRequestDto dto, CancellationToken cancellationToken)
    {
        var client = RequireScope("llm.chat");
        var requestId = (HttpContext.Items[CorrelationIdMiddleware.HeaderName] as string) ?? Guid.NewGuid().ToString("n");

        if (dto.Messages is null || dto.Messages.Count == 0)
        {
            throw new ArgumentException("`messages` must contain at least one message.");
        }

        var canonicalRequest = ToCanonicalRequest(dto);
        var selection = await _router.SelectAsync(canonicalRequest, client, cancellationToken);
        var provider = _providers.GetByName(selection.ProviderName)
            ?? throw new InvalidOperationException($"Provider '{selection.ProviderName}' resolved by router but not found in registry.");

        var sw = Stopwatch.StartNew();
        var success = false;
        string? errorCategory = null;
        LlmUsage? usage = null;

        try
        {
            var effectiveRequest = new LlmChatRequest
            {
                Model = selection.ResolvedModel,
                Messages = canonicalRequest.Messages,
                Temperature = canonicalRequest.Temperature,
                TopP = canonicalRequest.TopP,
                MaxTokens = canonicalRequest.MaxTokens,
                Stop = canonicalRequest.Stop,
                Stream = canonicalRequest.Stream,
                Tools = canonicalRequest.Tools,
                ToolChoice = canonicalRequest.ToolChoice,
                ResponseFormat = canonicalRequest.ResponseFormat,
            };

            if (dto.Stream)
            {
                await StreamResponseAsync(provider, effectiveRequest, requestId, cancellationToken,
                    onUsage: u => usage = u);
            }
            else
            {
                var response = await provider.ChatAsync(effectiveRequest, cancellationToken);
                usage = response.Usage;
                await Response.WriteAsJsonAsync(ToDto(response), JsonOptions, cancellationToken);
            }

            success = true;
        }
        catch (Exception ex)
        {
            errorCategory = ex.GetType().Name;
            throw;
        }
        finally
        {
            sw.Stop();
            await _usageLogger.LogAsync(new UsageRecord
            {
                RequestId = requestId,
                CorrelationId = requestId,
                ApplicationId = Guid.TryParse(client.ApplicationId, out var appId) ? appId : null,
                UserId = client.UserId,
                Provider = selection.ProviderName,
                Model = selection.ResolvedModel,
                RequestTimestamp = DateTimeOffset.UtcNow - sw.Elapsed,
                CompletionTimestamp = DateTimeOffset.UtcNow,
                PromptTokens = usage?.PromptTokens ?? 0,
                CompletionTokens = usage?.CompletionTokens ?? 0,
                TotalTokens = usage?.TotalTokens ?? 0,
                DurationMs = sw.ElapsedMilliseconds,
                Success = success,
                ErrorCategory = errorCategory,
            }, CancellationToken.None);
        }
    }

    private async Task StreamResponseAsync(
        ILlmProvider provider,
        LlmChatRequest request,
        string requestId,
        CancellationToken cancellationToken,
        Action<LlmUsage?> onUsage)
    {
        Response.ContentType = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        // Stable per-tool-call SSE index synthesis (see MapStreamToolCalls).
        var toolCallIndexById = new Dictionary<string, int>();
        var nextToolCallIndex = 0;

        await foreach (var chunk in provider.ChatStreamAsync(request, cancellationToken))
        {
            var dto = new ChatCompletionChunkDto
            {
                Id = chunk.Id,
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Model = chunk.Model,
                Provider = chunk.Provider,
                Choices = new List<ChatChunkChoiceDto>
                {
                    new()
                    {
                        Index = 0,
                        Delta = new ChatMessageDto
                        {
                            Role = "assistant",
                            Content = chunk.DeltaContent,
                            ToolCalls = MapStreamToolCalls(chunk.DeltaToolCalls, toolCallIndexById, ref nextToolCallIndex),
                        },
                        FinishReason = chunk.FinishReason,
                    },
                },
                Usage = chunk.Usage is null ? null : new UsageDto
                {
                    PromptTokens = chunk.Usage.PromptTokens,
                    CompletionTokens = chunk.Usage.CompletionTokens,
                    TotalTokens = chunk.Usage.TotalTokens,
                },
            };

            if (chunk.Usage is not null) onUsage(chunk.Usage);

            var json = JsonSerializer.Serialize(dto, JsonOptions);
            await Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);

            if (chunk.IsFinal) break;
        }

        await Response.WriteAsync("data: [DONE]\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    }

    private ClientContext RequireScope(string scope)
    {
        var client = ClientContextFactory.FromPrincipal(User);
        if (!client.HasScope(scope))
        {
            throw new UnauthorizedAccessException($"This API key does not have the required '{scope}' scope.");
        }
        return client;
    }

    private static LlmChatRequest ToCanonicalRequest(ChatCompletionRequestDto dto) => new()
    {
        Model = dto.Model,
        Messages = dto.Messages.Select(m => new LlmMessage
        {
            Role = m.Role,
            Content = m.Content,
            Name = m.Name,
            ToolCallId = m.ToolCallId,
            ToolCalls = m.ToolCalls?.Select(tc => new LlmToolCall
            {
                Id = tc.Id ?? Guid.NewGuid().ToString("n"),
                Name = tc.Function.Name ?? "",
                ArgumentsJson = tc.Function.Arguments ?? "{}",
                Index = tc.Index,
            }).ToList(),
        }).ToList(),
        Temperature = dto.Temperature,
        TopP = dto.TopP,
        MaxTokens = dto.MaxTokens,
        Stop = dto.Stop,
        Stream = dto.Stream,
        Tools = dto.Tools?.Select(t => new LlmToolDefinition
        {
            Name = t.Function.Name,
            Description = t.Function.Description,
            ParametersSchemaJson = t.Function.Parameters?.GetRawText() ?? "{}",
        }).ToList(),
        ToolChoice = null,
        ResponseFormat = dto.ResponseFormat?.Type,
        ProviderOverride = dto.Provider,
    };

    /// <summary>
    /// Converts canonical streamed tool-call deltas into OpenAI-shaped SSE delta
    /// entries. Providers that carry wire indexes (OpenAI-compatible upstreams) pass
    /// them through; for providers that deliver complete calls without indexes
    /// (Gemini, Ollama) a stable index is synthesized per call id so clients can
    /// correlate fragments the same way they do with OpenAI streams.
    /// </summary>
    private static List<ToolCallDto>? MapStreamToolCalls(
        IReadOnlyList<LlmToolCall>? deltaToolCalls,
        Dictionary<string, int> indexById,
        ref int nextIndex)
    {
        if (deltaToolCalls is null || deltaToolCalls.Count == 0) return null;

        var result = new List<ToolCallDto>(deltaToolCalls.Count);
        foreach (var tc in deltaToolCalls)
        {
            var index = tc.Index
                ?? (!string.IsNullOrEmpty(tc.Id) && indexById.TryGetValue(tc.Id, out var known) ? known : nextIndex++);

            if (!string.IsNullOrEmpty(tc.Id)) indexById[tc.Id] = index;

            result.Add(new ToolCallDto
            {
                Id = tc.Id,
                Index = index,
                Function = new FunctionCallDto { Name = tc.Name, Arguments = tc.ArgumentsJson },
            });
        }
        return result;
    }

    private static ChatCompletionResponseDto ToDto(LlmChatResponse response) => new()
    {
        Id = response.Id,
        Created = response.CreatedAt.ToUnixTimeSeconds(),
        Model = response.Model,
        Provider = response.Provider,
        Choices = new List<ChatChoiceDto>
        {
            new()
            {
                Index = 0,
                FinishReason = response.FinishReason,
                Message = new ChatMessageDto
                {
                    Role = response.Message.Role,
                    Content = response.Message.Content,
                    ToolCalls = response.Message.ToolCalls?.Select(tc => new ToolCallDto
                    {
                        Id = tc.Id,
                        Index = tc.Index,
                        Function = new FunctionCallDto { Name = tc.Name, Arguments = tc.ArgumentsJson },
                    }).ToList(),
                },
            },
        },
        Usage = response.Usage is null ? null : new UsageDto
        {
            PromptTokens = response.Usage.PromptTokens,
            CompletionTokens = response.Usage.CompletionTokens,
            TotalTokens = response.Usage.TotalTokens,
        },
    };
}
