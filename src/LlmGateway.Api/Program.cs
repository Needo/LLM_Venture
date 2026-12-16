using System.Threading.RateLimiting;
using LlmGateway.Api.Auth;
using LlmGateway.Api.Configuration;
using LlmGateway.Api.Middleware;
using LlmGateway.Application.Routing;
using LlmGateway.Application.Usage;
using LlmGateway.Contracts.Abstractions;
using LlmGateway.Infrastructure.Persistence;
using LlmGateway.Providers;
using LlmGateway.Providers.Anthropic;
using LlmGateway.Providers.Gemini;
using LlmGateway.Providers.Ollama;
using LlmGateway.Providers.OpenAi;
using LlmGateway.Providers.OpenAiCompatible;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi.Models;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------
// Logging (Serilog, structured, never logs secrets)
// ---------------------------------------------------------------------
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

// ---------------------------------------------------------------------
// Options binding
// ---------------------------------------------------------------------
builder.Services.Configure<RoutingOptions>(builder.Configuration.GetSection(RoutingOptions.SectionName));
builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection(AdminOptions.SectionName));
builder.Services.Configure<GatewayRateLimitOptions>(builder.Configuration.GetSection(GatewayRateLimitOptions.SectionName));

var providerConfigs = builder.Configuration.GetSection("Providers").Get<List<ProviderInstanceConfig>>()
                       ?? new List<ProviderInstanceConfig>();

// ---------------------------------------------------------------------
// Persistence (SQLite by default; switch to PostgreSQL via Database:Provider)
// ---------------------------------------------------------------------
var databaseProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "Data Source=llmgateway.db";

builder.Services.AddDbContext<GatewayDbContext>(options =>
{
    if (string.Equals(databaseProvider, "Postgres", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(databaseProvider, "PostgreSql", StringComparison.OrdinalIgnoreCase))
    {
        options.UseNpgsql(connectionString);
    }
    else
    {
        options.UseSqlite(connectionString);
    }
});

// ---------------------------------------------------------------------
// Provider adapters — one named HttpClient per configured provider instance
// ---------------------------------------------------------------------
foreach (var providerConfig in providerConfigs.Where(p => p.Enabled))
{
    builder.Services.AddHttpClient(providerConfig.Name, client =>
    {
        client.Timeout = TimeSpan.FromSeconds(180);
    });
}

builder.Services.AddSingleton<IEnumerable<ILlmProvider>>(sp =>
{
    var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
    var configuration = sp.GetRequiredService<IConfiguration>();
    var providers = new List<ILlmProvider>();

    foreach (var providerConfig in providerConfigs.Where(p => p.Enabled))
    {
        var apiKey = ResolveSecret(providerConfig.ApiKeySecretRef, configuration);
        var httpClient = httpClientFactory.CreateClient(providerConfig.Name);

        ILlmProvider provider = providerConfig.ProviderType switch
        {
            "Ollama" => new OllamaProvider(
                httpClient,
                new OllamaOptions { Name = providerConfig.Name, BaseUrl = providerConfig.BaseUrl },
                loggerFactory.CreateLogger<OllamaProvider>()),

            "OpenAI" => new OpenAiProvider(
                httpClient,
                new OpenAiCompatibleOptions
                {
                    Name = providerConfig.Name,
                    BaseUrl = string.IsNullOrWhiteSpace(providerConfig.BaseUrl) ? OpenAiProvider.DefaultBaseUrl : providerConfig.BaseUrl,
                    ApiKey = apiKey,
                },
                loggerFactory.CreateLogger<OpenAiProvider>()),

            "OpenAICompatible" => new OpenAiCompatibleProvider(
                httpClient,
                new OpenAiCompatibleOptions { Name = providerConfig.Name, BaseUrl = providerConfig.BaseUrl, ApiKey = apiKey },
                loggerFactory.CreateLogger($"LlmGateway.Providers.OpenAiCompatibleProvider.{providerConfig.Name}")),

            "Gemini" => new GeminiProvider(
                httpClient,
                string.IsNullOrWhiteSpace(providerConfig.BaseUrl)
                    ? new GeminiOptions { Name = providerConfig.Name, ApiKey = apiKey }
                    : new GeminiOptions { Name = providerConfig.Name, BaseUrl = providerConfig.BaseUrl, ApiKey = apiKey },
                loggerFactory.CreateLogger<GeminiProvider>()),

            "Anthropic" => new AnthropicProvider(
                httpClient,
                string.IsNullOrWhiteSpace(providerConfig.BaseUrl)
                    ? new AnthropicOptions { Name = providerConfig.Name, ApiKey = apiKey }
                    : new AnthropicOptions { Name = providerConfig.Name, BaseUrl = providerConfig.BaseUrl, ApiKey = apiKey },
                loggerFactory.CreateLogger<AnthropicProvider>()),

            _ => throw new InvalidOperationException(
                $"Provider '{providerConfig.Name}' has unsupported ProviderType '{providerConfig.ProviderType}'. " +
                "Supported types: Ollama, OpenAI, OpenAICompatible, Gemini, Anthropic."),
        };

        providers.Add(provider);
    }

    return providers;
});

builder.Services.AddSingleton<IProviderRegistry>(sp =>
    new ProviderRegistry(sp.GetRequiredService<IEnumerable<ILlmProvider>>()));

// ---------------------------------------------------------------------
// Application services
// ---------------------------------------------------------------------
builder.Services.AddScoped<ILlmRouter, LlmRouter>();
builder.Services.AddScoped<IUsageLogger, UsageLogger>();

// ---------------------------------------------------------------------
// Authentication / Authorization
// ---------------------------------------------------------------------
builder.Services
    .AddAuthentication(ApiKeyAuthenticationOptions.SchemeName)
    .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationOptions.SchemeName, _ => { });

builder.Services.AddAuthorization();

// ---------------------------------------------------------------------
// Rate limiting — partitioned per API key (falls back to remote IP)
// ---------------------------------------------------------------------
var rateLimitOptions = builder.Configuration.GetSection(GatewayRateLimitOptions.SectionName).Get<GatewayRateLimitOptions>()
                        ?? new GatewayRateLimitOptions();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var partitionKey = context.Request.Headers["X-API-Key"].FirstOrDefault()
            ?? context.Request.Headers.Authorization.FirstOrDefault()
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimitOptions.PermitLimit,
            Window = TimeSpan.FromSeconds(rateLimitOptions.WindowSeconds),
            QueueLimit = rateLimitOptions.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        });
    });
});

// ---------------------------------------------------------------------
// Health checks
// ---------------------------------------------------------------------
builder.Services.AddHealthChecks()
    .AddDbContextCheck<GatewayDbContext>("database");

// ---------------------------------------------------------------------
// MVC / Swagger
// ---------------------------------------------------------------------
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Universal LLM Gateway API",
        Version = "v1",
        Description = "OpenAI-compatible gateway routing chat/embeddings requests to local and cloud LLM providers.",
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        In = ParameterLocation.Header,
        Description = "Gateway API key: `Authorization: Bearer <key>` (or use X-API-Key header).",
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" } },
            Array.Empty<string>()
        },
    });
});

var app = builder.Build();

// ---------------------------------------------------------------------
// Ensure the database exists / is migrated on startup (dev convenience;
// production deployments should run migrations explicitly instead).
// ---------------------------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
    db.Database.EnsureCreated();
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ErrorHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Universal LLM Gateway API v1");
    });
}

app.UseSerilogRequestLogging();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// The GlobalLimiter configured above already applies to every request once
// UseRateLimiter() runs, so no per-endpoint policy attachment is needed here.
app.MapControllers();

app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => false, // liveness = process is up, no dependency checks
});

app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => true, // readiness = all registered checks (db, etc.)
});

app.Run();

static string? ResolveSecret(string? secretRef, IConfiguration configuration)
{
    if (string.IsNullOrWhiteSpace(secretRef)) return null;

    // Try configuration first (appsettings, user-secrets, env vars all flow through IConfiguration),
    // then fall back to a raw environment variable lookup for deployment-time secrets.
    return configuration[secretRef] ?? Environment.GetEnvironmentVariable(secretRef);
}

