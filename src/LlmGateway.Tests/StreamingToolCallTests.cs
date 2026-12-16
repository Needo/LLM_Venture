using LlmGateway.Contracts.Models;
using LlmGateway.Providers.Anthropic;
using LlmGateway.Providers.Gemini;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LlmGateway.Tests;

/// <summary>
/// Streaming tool-call coverage: OpenAI-compatible fragment pass-through,
/// Anthropic tool_use/input_json_delta accumulation, and Gemini functionCall
/// parts. These guard the path Cline-style tool-calling clients depend on.
/// </summary>
public class StreamingToolCallTests
{
    private static LlmChatRequest SampleRequest(string model) => new()
    {
        Model = model,
        Messages = new List<LlmMessage> { new() { Role = "user", Content = "Read app.log" } },
    };

    [Fact]
    public async Task OpenAiCompatible_Stream_PassesThroughToolCallFragments()
    {
        var body = string.Join("\n\n",
            """data: {"id":"c1","model":"test-model","choices":[{"index":0,"delta":{"role":"assistant","content":""},"finish_reason":null}]}""",
            """data: {"id":"c1","model":"test-model","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"read_file","arguments":""}}]},"finish_reason":null}]}""",
            """data: {"id":"c1","model":"test-model","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"path\":"}}]},"finish_reason":null}]}""",
            """data: {"id":"c1","model":"test-model","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"app.log\"}"}}]},"finish_reason":"tool_calls"}]}""",
            "data: [DONE]");

        var handler = new FakeHttpMessageHandler(body, contentType: "text/event-stream");
        var httpClient = new HttpClient(handler);
        var options = new OpenAiCompatibleOptions { Name = "test-provider", BaseUrl = "http://localhost:1234/v1" };
        var provider = new OpenAiCompatibleProvider(httpClient, options, NullLogger.Instance);

        var chunks = new List<LlmChatChunk>();
        await foreach (var chunk in provider.ChatStreamAsync(SampleRequest("test-model")))
        {
            chunks.Add(chunk);
        }

        // The opening fragment carries id + name; later fragments carry arguments only.
        var opening = chunks.First(c => c.DeltaToolCalls is { Count: > 0 }).DeltaToolCalls![0];
        Assert.Equal("call_1", opening.Id);
        Assert.Equal("read_file", opening.Name);
        Assert.Equal(0, opening.Index);
        Assert.Equal("", opening.ArgumentsJson);

        // Clients concatenate argument fragments in index order — verify they reassemble.
        var assembled = string.Concat(chunks
            .SelectMany(c => c.DeltaToolCalls ?? Array.Empty<LlmToolCall>())
            .Select(tc => tc.ArgumentsJson));
        Assert.Equal("""{"path":"app.log"}""", assembled);

        // The provider's finish_reason surfaces to canonical consumers.
        Assert.Contains(chunks, c => c.FinishReason == "tool_calls");
    }

    [Fact]
    public async Task Anthropic_Stream_AccumulatesToolUseInputJsonFragments()
    {
        var body = string.Join("\n",
            """event: message_start""",
            """data: {"type":"message_start","message":{"id":"msg_1","model":"claude-test","role":"assistant","content":[],"usage":{"input_tokens":10}}}""",
            """event: content_block_start""",
            """data: {"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_1","name":"read_file"}}""",
            """event: content_block_delta""",
            """data: {"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"path\":"}}""",
            """event: content_block_delta""",
            """data: {"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"\"app.log\"}"}}""",
            """event: content_block_stop""",
            """data: {"type":"content_block_stop","index":0}""",
            """event: message_delta""",
            """data: {"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":8}}""",
            """event: message_stop""",
            """data: {"type":"message_stop"}""");

        var handler = new FakeHttpMessageHandler(body, contentType: "text/event-stream");
        var httpClient = new HttpClient(handler);
        var options = new AnthropicOptions { Name = "anthropic-test", ApiKey = "test-key" };
        var provider = new AnthropicProvider(httpClient, options, NullLogger<AnthropicProvider>.Instance);

        var chunks = new List<LlmChatChunk>();
        await foreach (var chunk in provider.ChatStreamAsync(SampleRequest("claude-test")))
        {
            chunks.Add(chunk);
        }

        // content_block_start announces the tool call (id + name, empty arguments).
        var opening = chunks.First(c => c.DeltaToolCalls is { Count: > 0 }).DeltaToolCalls![0];
        Assert.Equal("toolu_1", opening.Id);
        Assert.Equal("read_file", opening.Name);
        Assert.Equal(0, opening.Index);
        Assert.Equal("", opening.ArgumentsJson);

        // input_json_delta fragments concatenate into the complete arguments JSON.
        var assembled = string.Concat(chunks
            .SelectMany(c => c.DeltaToolCalls ?? Array.Empty<LlmToolCall>())
            .Select(tc => tc.ArgumentsJson));
        Assert.Equal("""{"path":"app.log"}""", assembled);

        // message_delta carries the normalized finish reason and usage.
        var final = chunks.Last(c => c.IsFinal);
        Assert.Equal("tool_calls", final.FinishReason);
        Assert.NotNull(final.Usage);
    }

    [Fact]
    public async Task Gemini_Stream_MapsFunctionCallParts()
    {
        var body = string.Join("\n\n",
            """data: {"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"name":"read_file","args":{"path":"app.log"}}}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":5,"candidatesTokenCount":3},"modelVersion":"gemini-test"}""");

        var handler = new FakeHttpMessageHandler(body, contentType: "text/event-stream");
        var httpClient = new HttpClient(handler);
        var options = new GeminiOptions { Name = "gemini-test", ApiKey = "test-key" };
        var provider = new GeminiProvider(httpClient, options, NullLogger<GeminiProvider>.Instance);

        var chunks = new List<LlmChatChunk>();
        await foreach (var chunk in provider.ChatStreamAsync(SampleRequest("gemini-test")))
        {
            chunks.Add(chunk);
        }

        var streamChunk = Assert.Single(chunks);
        var toolCall = Assert.Single(streamChunk.DeltaToolCalls!);
        Assert.Equal("read_file", toolCall.Name);
        Assert.Equal(0, toolCall.Index);
        Assert.Equal("""{"path":"app.log"}""", toolCall.ArgumentsJson);
        Assert.False(string.IsNullOrEmpty(toolCall.Id));
    }
}