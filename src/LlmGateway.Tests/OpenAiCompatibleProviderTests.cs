using LlmGateway.Contracts.Models;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LlmGateway.Tests;

public class OpenAiCompatibleProviderTests
{
    [Fact]
    public async Task ChatAsync_MapsWireResponseToCanonicalResponse()
    {
        const string body = """
        {
          "id": "chatcmpl-123",
          "model": "qwen2.5-7b",
          "choices": [
            {
              "index": 0,
              "message": { "role": "assistant", "content": "Hello there!" },
              "finish_reason": "stop"
            }
          ],
          "usage": { "prompt_tokens": 10, "completion_tokens": 4, "total_tokens": 14 }
        }
        """;

        var handler = new FakeHttpMessageHandler(body);
        var httpClient = new HttpClient(handler);
        var options = new OpenAiCompatibleOptions { Name = "test-provider", BaseUrl = "http://localhost:1234/v1" };
        var provider = new OpenAiCompatibleProvider(httpClient, options, NullLogger.Instance);

        var request = new LlmChatRequest
        {
            Model = "qwen2.5-7b",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "Hi" } },
        };

        var response = await provider.ChatAsync(request);

        Assert.Equal("test-provider", response.Provider);
        Assert.Equal("qwen2.5-7b", response.Model);
        Assert.Equal("Hello there!", response.Message.Content);
        Assert.Equal("stop", response.FinishReason);
        Assert.NotNull(response.Usage);
        Assert.Equal(14, response.Usage!.TotalTokens);
    }

    [Fact]
    public async Task ChatAsync_NonSuccessStatusCode_ThrowsProviderHttpException()
    {
        var handler = new FakeHttpMessageHandler("{\"error\":\"boom\"}", System.Net.HttpStatusCode.InternalServerError);
        var httpClient = new HttpClient(handler);
        var options = new OpenAiCompatibleOptions { Name = "test-provider", BaseUrl = "http://localhost:1234/v1" };
        var provider = new OpenAiCompatibleProvider(httpClient, options, NullLogger.Instance);

        var request = new LlmChatRequest
        {
            Model = "qwen2.5-7b",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "Hi" } },
        };

        await Assert.ThrowsAsync<ProviderHttpException>(() => provider.ChatAsync(request));
    }

    [Fact]
    public async Task GetModelsAsync_MapsModelList()
    {
        const string body = """
        { "data": [ { "id": "qwen2.5-7b", "owned_by": "local" } ] }
        """;

        var handler = new FakeHttpMessageHandler(body);
        var httpClient = new HttpClient(handler);
        var options = new OpenAiCompatibleOptions { Name = "test-provider", BaseUrl = "http://localhost:1234/v1" };
        var provider = new OpenAiCompatibleProvider(httpClient, options, NullLogger.Instance);

        var models = await provider.GetModelsAsync();

        Assert.Single(models);
        Assert.Equal("qwen2.5-7b", models[0].Id);
        Assert.Equal("test-provider", models[0].Provider);
    }
}
