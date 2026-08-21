using LlmGateway.Application.Routing;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Contracts.Models;
using LlmGateway.Infrastructure.Persistence;
using LlmGateway.Providers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LlmGateway.Tests;

public class LlmRouterTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly GatewayDbContext _db;

    public LlmRouterTests()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<GatewayDbContext>().UseSqlite(_connection).Options;
        _db = new GatewayDbContext(options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task SelectAsync_ExplicitProviderOverride_ReturnsThatProvider()
    {
        var registry = new ProviderRegistry(new ILlmProvider[] { new FakeLlmProvider("ollama-local") });
        var router = new LlmRouter(registry, _db, Options.Create(new RoutingOptions()), NullLogger<LlmRouter>.Instance);

        var request = new LlmChatRequest
        {
            Model = "llama3.1",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "hi" } },
            ProviderOverride = "ollama-local",
        };

        var selection = await router.SelectAsync(request, new ClientContext { ApplicationId = "app-1" });

        Assert.Equal("ollama-local", selection.ProviderName);
        Assert.Equal("llama3.1", selection.ResolvedModel);
    }

    [Fact]
    public async Task SelectAsync_ConfigAlias_ResolvesToConfiguredProviderAndModel()
    {
        var registry = new ProviderRegistry(new ILlmProvider[] { new FakeLlmProvider("openai-prod") });
        var routingOptions = new RoutingOptions
        {
            Aliases = new Dictionary<string, RoutingAliasEntry>
            {
                ["cloud-smart"] = new() { Provider = "openai-prod", Model = "gpt-4o" },
            },
        };
        var router = new LlmRouter(registry, _db, Options.Create(routingOptions), NullLogger<LlmRouter>.Instance);

        var request = new LlmChatRequest
        {
            Model = "cloud-smart",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "hi" } },
        };

        var selection = await router.SelectAsync(request, new ClientContext { ApplicationId = "app-1" });

        Assert.Equal("openai-prod", selection.ProviderName);
        Assert.Equal("gpt-4o", selection.ResolvedModel);
    }

    [Fact]
    public async Task SelectAsync_UnresolvableModel_ThrowsRoutingException()
    {
        var registry = new ProviderRegistry(Array.Empty<ILlmProvider>());
        var router = new LlmRouter(registry, _db, Options.Create(new RoutingOptions()), NullLogger<LlmRouter>.Instance);

        var request = new LlmChatRequest
        {
            Model = "nonexistent-model",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "hi" } },
        };

        await Assert.ThrowsAsync<RoutingException>(
            () => router.SelectAsync(request, new ClientContext { ApplicationId = "app-1" }));
    }

    [Fact]
    public async Task SelectAsync_LocalOnlyClient_RejectsNonLocalProvider()
    {
        _db.Providers.Add(new LlmGateway.Domain.Entities.ProviderConfig
        {
            Name = "openai-prod",
            ProviderType = "OpenAI",
            BaseUrl = "https://api.openai.com/v1",
        });
        await _db.SaveChangesAsync();

        var registry = new ProviderRegistry(new ILlmProvider[] { new FakeLlmProvider("openai-prod") });
        var router = new LlmRouter(registry, _db, Options.Create(new RoutingOptions()), NullLogger<LlmRouter>.Instance);

        var request = new LlmChatRequest
        {
            Model = "gpt-4o",
            Messages = new List<LlmMessage> { new() { Role = "user", Content = "hi" } },
            ProviderOverride = "openai-prod",
        };

        var client = new ClientContext { ApplicationId = "app-1", LocalOnly = true };

        await Assert.ThrowsAsync<RoutingException>(() => router.SelectAsync(request, client));
    }
}
