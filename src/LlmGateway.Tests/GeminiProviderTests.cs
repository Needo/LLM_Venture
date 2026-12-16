using LlmGateway.Contracts.Models;
using LlmGateway.Providers.Gemini;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LlmGateway.Tests;

public class GeminiProviderTests
{
    [Fact]
    public async Task ChatAsync_MapsWireResponseToCanonicalResponse()
    {
        const string body = """
        {
          "candidates": [
            {
              "content": { "role": "model", "parts": [ { "text": "Hello there!" } ] },
              "finishReason": "STOP"
            }
          ],
          "usageMetadata": { "promptTokenCount": 8, "candidatesTokenCount": 3, "totalTokenCount": 11 },
          "modelVersion": "gemini-2.0-flash"
        }
        """;

        var handler = new FakeHttpMessageHandler(body);
        var httpClient = new HttpClient(handler);
        var options = new GeminiOptions { Name = "gemini-prod", ApiKey = "test-key" };
        var provider = new GeminiProvider(httpClient, options, NullLogger<GeminiProvider>.Instance);

        var request = new LlmChatRequest
        {
            Model = "gemini-2.0-flash",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "Hi" } },
        };

        var response = await provider.ChatAsync(request);

        Assert.Equal("gemini-prod", response.Provider);
        Assert.Equal("Hello there!", response.Message.Content);
        Assert.Equal("stop", response.FinishReason);
        Assert.NotNull(response.Usage);
        Assert.Equal(11, response.Usage!.TotalTokens);
    }

    [Fact]
    public async Task ChatAsync_NonSuccessStatusCode_ThrowsProviderHttpException()
    {
        var handler = new FakeHttpMessageHandler("{\"error\":\"boom\"}", System.Net.HttpStatusCode.Unauthorized);
        var httpClient = new HttpClient(handler);
        var options = new GeminiOptions { Name = "gemini-prod", ApiKey = "bad-key" };
        var provider = new GeminiProvider(httpClient, options, NullLogger<GeminiProvider>.Instance);

        var request = new LlmChatRequest
        {
            Model = "gemini-2.0-flash",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "Hi" } },
        };

        await Assert.ThrowsAsync<ProviderHttpException>(() => provider.ChatAsync(request));
    }

    [Fact]
    public async Task GetModelsAsync_StripsModelsPrefix()
    {
        const string body = """
        { "models": [ { "name": "models/gemini-2.0-flash", "displayName": "Gemini 2.0 Flash" } ] }
        """;

        var handler = new FakeHttpMessageHandler(body);
        var httpClient = new HttpClient(handler);
        var options = new GeminiOptions { Name = "gemini-prod", ApiKey = "test-key" };
        var provider = new GeminiProvider(httpClient, options, NullLogger<GeminiProvider>.Instance);

        var models = await provider.GetModelsAsync();

        Assert.Single(models);
        Assert.Equal("gemini-2.0-flash", models[0].Id);
    }
}
