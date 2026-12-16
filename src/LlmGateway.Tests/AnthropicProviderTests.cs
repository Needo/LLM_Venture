using LlmGateway.Contracts.Models;
using LlmGateway.Providers.Anthropic;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LlmGateway.Tests;

public class AnthropicProviderTests
{
    [Fact]
    public async Task ChatAsync_MapsWireResponseToCanonicalResponse()
    {
        const string body = """
        {
          "id": "msg_123",
          "model": "claude-3-5-sonnet-latest",
          "role": "assistant",
          "content": [ { "type": "text", "text": "Hello there!" } ],
          "stop_reason": "end_turn",
          "usage": { "input_tokens": 10, "output_tokens": 4 }
        }
        """;

        var handler = new FakeHttpMessageHandler(body);
        var httpClient = new HttpClient(handler);
        var options = new AnthropicOptions { Name = "anthropic-prod", ApiKey = "test-key" };
        var provider = new AnthropicProvider(httpClient, options, NullLogger<AnthropicProvider>.Instance);

        var request = new LlmChatRequest
        {
            Model = "claude-3-5-sonnet-latest",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "Hi" } },
        };

        var response = await provider.ChatAsync(request);

        Assert.Equal("anthropic-prod", response.Provider);
        Assert.Equal("Hello there!", response.Message.Content);
        Assert.Equal("stop", response.FinishReason);
        Assert.NotNull(response.Usage);
        Assert.Equal(14, response.Usage!.TotalTokens);
    }

    [Fact]
    public async Task ChatAsync_NonSuccessStatusCode_ThrowsProviderHttpException()
    {
        var handler = new FakeHttpMessageHandler("{\"error\":\"boom\"}", System.Net.HttpStatusCode.TooManyRequests);
        var httpClient = new HttpClient(handler);
        var options = new AnthropicOptions { Name = "anthropic-prod", ApiKey = "test-key" };
        var provider = new AnthropicProvider(httpClient, options, NullLogger<AnthropicProvider>.Instance);

        var request = new LlmChatRequest
        {
            Model = "claude-3-5-sonnet-latest",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "Hi" } },
        };

        await Assert.ThrowsAsync<ProviderHttpException>(() => provider.ChatAsync(request));
    }

    [Fact]
    public async Task CreateEmbeddingsAsync_ThrowsNotSupported()
    {
        var handler = new FakeHttpMessageHandler("{}");
        var httpClient = new HttpClient(handler);
        var options = new AnthropicOptions { Name = "anthropic-prod", ApiKey = "test-key" };
        var provider = new AnthropicProvider(httpClient, options, NullLogger<AnthropicProvider>.Instance);

        await Assert.ThrowsAsync<NotSupportedException>(
            () => provider.CreateEmbeddingsAsync(new LlmEmbeddingRequest { Model = "x", Input = new List<string> { "a" } }));
    }
}
