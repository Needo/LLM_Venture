# Universal LLM Gateway API — Implementation Plan & Build Prompt

## 1. Objective

Build a production-oriented ASP.NET Core Web API in C# that acts as a single, provider-agnostic gateway for Large Language Models.

External clients call **our API only**. The gateway routes requests to local or cloud providers:

- Ollama
- LM Studio
- OpenAI
- Google Gemini
- Anthropic Claude
- Any future provider through a pluggable adapter model
- OpenAI-compatible self-hosted servers such as vLLM, llama.cpp, LocalAI, text-generation-webui, etc.

The API should support OpenAI-compatible endpoints where practical, while also exposing management/admin endpoints.

Primary principle:

    Client -> Universal LLM Gateway -> Provider Adapter -> LLM Provider/Server

Clients must not need provider-specific URLs, SDKs, credentials, or request formats.

---

## 2. Recommended Technology

- .NET 10 / latest supported ASP.NET Core LTS-compatible target
- C# latest stable language version
- ASP.NET Core Web API
- Built-in dependency injection
- HttpClientFactory
- Polly / Microsoft resilience handlers
- Entity Framework Core
- PostgreSQL for production; SQLite allowed for local development
- Redis for distributed rate limiting, caching, and quota counters
- OpenTelemetry for tracing/metrics/logs
- Serilog for structured logging
- ASP.NET Core Identity or custom JWT/OIDC integration
- Vector database abstraction: pgvector first, optionally Qdrant/Chroma later
- Background processing abstraction using BackgroundService initially; allow Hangfire/Quartz later
- Swagger/OpenAPI

Do not over-engineer the first version, but design clear extension points.

---

## 3. Architecture

Use a modular architecture:

    src/
      LlmGateway.Api
      LlmGateway.Application
      LlmGateway.Domain
      LlmGateway.Infrastructure
      LlmGateway.Providers
      LlmGateway.Contracts

Optional later modules:

      LlmGateway.Rag
      LlmGateway.Documents
      LlmGateway.Tools
      LlmGateway.Monitoring

Suggested flow:

    External Client
         |
         v
    API Gateway / Middleware
         |
         +-- API Key / JWT Authentication
         +-- Authorization
         +-- Rate Limit
         +-- Quota Check
         |
         v
    LLM Orchestrator
         |
         +-- Model Registry
         +-- Provider Router
         +-- Conversation Manager
         +-- Tool Orchestrator
         +-- RAG Context Builder
         |
         v
    Provider Adapter
         |
         +-- Ollama
         +-- LM Studio / OpenAI-compatible
         +-- OpenAI
         +-- Gemini
         +-- Anthropic
         +-- Generic OpenAI-compatible
         |
         v
    Response Normalizer
         |
         +-- Token/Usage Capture
         +-- Logging
         +-- Metrics
         |
         v
    External Client

---

## 4. Core Abstractions

Create provider-independent contracts.

Example:

```csharp
public interface ILlmProvider
{
    string ProviderName { get; }

    Task<IReadOnlyList<LlmModelInfo>> GetModelsAsync(
        CancellationToken cancellationToken = default);

    Task<LlmChatResponse> ChatAsync(
        LlmChatRequest request,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<LlmChatChunk> ChatStreamAsync(
        LlmChatRequest request,
        CancellationToken cancellationToken = default);

    Task<LlmEmbeddingResponse> CreateEmbeddingsAsync(
        LlmEmbeddingRequest request,
        CancellationToken cancellationToken = default);

    Task<LlmHealthResult> CheckHealthAsync(
        CancellationToken cancellationToken = default);
}
```

Do not leak provider-specific DTOs outside provider implementations.

Create canonical internal models:

- LlmChatRequest
- LlmMessage
- LlmToolDefinition
- LlmChatResponse
- LlmChatChunk
- LlmUsage
- LlmModelInfo
- LlmEmbeddingRequest
- LlmEmbeddingResponse

Use a ProviderCapabilities model to indicate support for:

- Chat
- Streaming
- Embeddings
- Tool/function calling
- Vision
- JSON/structured output
- Reasoning if exposed
- Usage/token reporting

---

## 5. Provider Adapters

### 5.1 Generic OpenAI-Compatible Provider

Implement this first because it can support:

- LM Studio
- vLLM
- LocalAI
- llama.cpp servers with compatible APIs
- OpenRouter-like compatible services where appropriate
- Other future OpenAI-compatible servers

Configuration example:

```json
{
  "Name": "local-lmstudio",
  "ProviderType": "OpenAICompatible",
  "BaseUrl": "http://192.168.1.100:1234/v1",
  "ApiKeySecretRef": "local-placeholder",
  "Enabled": true
}
```

### 5.2 Ollama

Support:

- Chat
- Generate if needed
- Streaming
- Model discovery
- Embeddings
- Health

### 5.3 OpenAI

Use official/current supported API patterns. Support:

- Chat/responses as appropriate
- Streaming
- Embeddings
- Tool calling
- Usage capture

### 5.4 Gemini

Adapter must translate canonical requests to Gemini's current API.

### 5.5 Anthropic Claude

Adapter must translate canonical requests to Anthropic's current Messages API.

All cloud provider secrets must remain server-side.

---

## 6. Routing

Implement a routing service:

```csharp
public interface ILlmRouter
{
    Task<ProviderSelection> SelectAsync(
        LlmChatRequest request,
        ClientContext client,
        CancellationToken cancellationToken);
}
```

Routing rules may consider:

- Explicit provider requested by client
- Explicit model requested
- Alias such as `fast`, `smart`, `cheap`, `local`
- Provider/model health
- Capability requirements
- Cost policy
- Client permissions
- Current provider load
- Fallback order

Example aliases:

    local-fast -> Ollama/qwen-small
    local-large -> LM Studio/qwen-large
    cloud-smart -> Claude/OpenAI/Gemini configured model
    auto -> policy-based selection

Never silently route a client requesting `local-only` to a cloud provider.

---

## 7. Public API

Make the main API broadly OpenAI-compatible.

### Models

    GET /v1/models

### Chat

    POST /v1/chat/completions

Support:

- messages
- model
- temperature
- max_tokens where meaningful
- stream
- tools
- tool_choice
- response_format where supported

### Embeddings

    POST /v1/embeddings

### Optional Responses-style endpoint

    POST /v1/responses

### Gateway-specific endpoints

    GET  /api/health
    GET  /api/providers
    GET  /api/models
    GET  /api/usage
    GET  /api/conversations
    POST /api/conversations

Admin:

    POST /api/admin/providers
    PUT  /api/admin/providers/{id}
    POST /api/admin/models
    GET  /api/admin/usage
    GET  /api/admin/metrics
    GET  /api/admin/health

---

## 8. Authentication and Authorization

Support both:

### API Keys

Use a header:

    Authorization: Bearer <gateway-api-key>

or optionally:

    X-API-Key: <gateway-api-key>

Requirements:

- Store only hashed API keys
- Show plaintext key only once on creation
- Key belongs to an application/client/user
- Enable/disable/revoke
- Expiration
- Scopes/permissions
- Optional IP allowlist

Example scopes:

- llm.chat
- llm.embeddings
- rag.query
- admin.providers
- admin.usage

### User Authentication

Support:

- JWT bearer tokens
- ASP.NET Core Identity initially
- Future OIDC/Entra ID integration

Authorization should be policy-based.

---

## 9. Usage, Token Logging and Quotas

Persist usage records with:

- Request ID
- Correlation ID
- Client/application ID
- User ID if available
- Provider
- Model
- Request timestamp
- Completion timestamp
- Prompt tokens
- Completion tokens
- Total tokens
- Estimated cost
- Duration
- Success/failure
- Error category

Do not store full prompts/responses by default.

Make payload logging configurable:

    None
    MetadataOnly
    Redacted
    FullEncrypted

Quota examples:

- Requests per minute
- Tokens per minute
- Requests per day
- Tokens per day
- Monthly cost limit
- Per-user limit
- Per-application limit

---

## 10. Rate Limiting

Implement:

- Per API key
- Per user
- Per IP
- Global/provider concurrency limits

Use ASP.NET Core rate limiting for simple deployments.

For distributed deployments, support Redis-backed counters/limits.

Return useful standard HTTP errors such as 429.

---

## 11. Request/Response Logging

Requirements:

- Generate or propagate correlation ID
- Structured logs
- Never log secrets/API keys
- Configurable payload logging
- Sensitive-data redaction pipeline
- Separate audit logging from application logs

Capture:

- Route
- Client
- Provider
- Model
- Latency
- Status
- Token usage
- Error code

---

## 12. Resilience

Use HttpClientFactory and resilience policies.

Implement:

- Configurable timeout
- Retry only for transient failures
- Exponential backoff with jitter
- Circuit breaker
- Provider fallback where policy allows
- Cancellation propagation

Do not retry non-idempotent requests blindly if doing so may duplicate provider work/cost.

Streaming requires separate handling from normal request retries.

---

## 13. Health Checks and Monitoring

Health hierarchy:

- Gateway alive
- Database reachable
- Redis reachable
- Each provider reachable
- Model available where detectable

Expose:

    GET /health/live
    GET /health/ready

Collect metrics:

- Request count
- Error rate
- Latency
- Active requests
- Requests by provider/model
- Token usage
- Quota consumption
- Provider failures

Use OpenTelemetry so Prometheus/Grafana or another backend can be added.

---

## 14. Local GPU / Model Monitoring

For local providers, create an optional monitoring subsystem.

Collect when available:

- GPU name
- VRAM total
- VRAM used
- GPU utilization
- Temperature
- Power draw
- Process information
- Loaded models
- Context/model limits where available

Do not make NVIDIA-specific tooling a hard dependency of the core gateway.

Create:

```csharp
public interface IGpuMetricsProvider
{
    Task<IReadOnlyList<GpuMetric>> GetMetricsAsync(
        CancellationToken cancellationToken = default);
}
```

First implementation may call `nvidia-smi` safely with timeout/error handling. Keep the interface open for NVML or AMD implementations later.

---

## 15. Conversation Management

Store conversations separately from provider requests.

Entities:

- Conversation
- ConversationParticipant
- Message
- MessageMetadata

Support:

- Create conversation
- Continue conversation
- List conversations
- Delete conversation
- Retention policy
- User/application ownership

The gateway may build the provider request from stored conversation history.

Do not force conversation persistence for stateless OpenAI-compatible requests.

---

## 16. Tool / Function Calling

Use canonical tool definitions internally.

Flow:

    Client defines tools
          |
          v
    Provider receives translated tool definitions
          |
          v
    Model requests tool call
          |
          v
    Gateway validates allowed tool
          |
          v
    Tool executor runs approved tool
          |
          v
    Result returned to model
          |
          v
    Final response returned to client

Important security requirements:

- Tools must be explicitly registered/allowed
- Never allow arbitrary shell execution by default
- Per-client tool permissions
- Timeouts
- Input validation
- Audit logs

Tool types can later include:

- HTTP APIs
- Database queries through restricted adapters
- Internal business services
- Document search/RAG
- Custom plugins

---

## 17. RAG

Create a provider-neutral RAG subsystem.

Pipeline:

    Document
       |
       v
    Parse
       |
       v
    Chunk
       |
       v
    Embed
       |
       v
    Vector Store
       |
       v
    Retrieve top matches
       |
       v
    Optional rerank
       |
       v
    Inject context into LLM request

Interfaces:

```csharp
public interface IDocumentIngestionService { ... }
public interface IEmbeddingProvider { ... }
public interface IVectorStore { ... }
public interface IRagRetriever { ... }
```

Start with PostgreSQL + pgvector if the application already uses PostgreSQL.

Store document metadata, source, permissions and chunk references.

RAG queries must respect user/application permissions.

---

## 18. Document Processing

Support a pluggable ingestion pipeline.

Initial formats:

- PDF
- DOCX
- TXT
- Markdown
- HTML
- CSV

Pipeline stages:

1. Upload
2. Virus/security validation hook
3. Text extraction
4. OCR hook for scanned PDFs later
5. Normalize
6. Chunk
7. Embed
8. Index
9. Track processing status

Use background jobs for large documents.

Expose:

    POST /api/documents
    GET  /api/documents/{id}
    GET  /api/documents/{id}/status
    DELETE /api/documents/{id}

---

## 19. LAN / VPN Security

The inference server and gateway should not be exposed publicly without protection.

Recommended deployment:

    Internet / Client
          |
          v
    Reverse Proxy / VPN / Zero Trust
          |
          v
    Universal LLM Gateway
          |
          +---- Cloud APIs over HTTPS
          |
          +---- Local network
                    |
                    +-- LM Studio
                    +-- Ollama

Options:

- LAN-only binding
- Firewall allowlist
- Tailscale/WireGuard
- Reverse proxy
- TLS
- IP allowlist
- API keys/JWT

Do not expose LM Studio or Ollama management ports directly to the internet.

---

## 20. Configuration and Secret Management

Configuration should support:

- appsettings.json for non-secret defaults
- Environment variables
- User secrets for development
- Production secret store later

Never store provider API keys in plain text database fields.

Use secret references in database configuration, for example:

    openai-prod-key -> resolved from secret provider

---

## 21. Database Model

Suggested initial tables:

- Users
- Applications
- ApiKeys
- ApiKeyScopes
- Providers
- Models
- ModelAliases
- RoutingPolicies
- UsageRecords
- Quotas
- Conversations
- ConversationMessages
- Documents
- DocumentChunks
- EmbeddingJobs
- ToolDefinitions
- ToolExecutionAudit

Add indexes for:

- timestamp
- client/application
- provider/model
- conversation ID
- quota period

---

## 22. Streaming

Support Server-Sent Events for OpenAI-compatible streaming.

Requirements:

- Stream provider chunks without buffering the entire response
- Propagate cancellation when client disconnects
- Capture final usage if provider supplies it
- Correctly translate provider-specific stream formats into canonical chunks

Test streaming separately for:

- LM Studio
- Ollama
- OpenAI-compatible provider
- OpenAI cloud

---

## 23. Error Model

Define consistent gateway errors:

```json
{
  "error": {
    "code": "provider_unavailable",
    "message": "The selected provider is currently unavailable.",
    "request_id": "..."
  }
}
```

Possible codes:

- invalid_request
- unauthorized
- forbidden
- rate_limited
- quota_exceeded
- model_not_found
- provider_unavailable
- provider_timeout
- unsupported_capability
- tool_execution_failed
- document_processing_failed
- internal_error

Do not expose provider secrets or raw internal stack traces.

---

## 24. Implementation Phases

### Phase 1 — MVP

Implement:

- ASP.NET Core solution
- Canonical contracts
- Generic OpenAI-compatible provider
- Ollama provider
- LM Studio through generic provider
- OpenAI provider
- /v1/models
- /v1/chat/completions
- Streaming
- API key authentication
- Basic user/admin roles
- Basic provider/model routing
- PostgreSQL/SQLite persistence
- Usage/token logging
- Rate limiting
- Health checks
- Swagger
- Unit tests

### Phase 2

Add:

- Gemini
- Anthropic
- Quotas
- Retry/circuit breaker/fallback
- Conversation persistence
- Admin UI/API
- Redis distributed limits
- OpenTelemetry dashboards
- GPU monitoring

### Phase 3

Add:

- RAG
- Document ingestion
- pgvector
- Tool/function execution
- Structured output improvements
- Background document jobs

### Phase 4

Add:

- Multi-node deployment
- Advanced routing policies
- Cost-aware routing
- Provider failover
- OIDC/Entra ID
- Audit/compliance features

---

## 25. Testing Requirements

Create:

- Unit tests for each provider adapter
- Contract tests using mock HTTP servers
- Routing tests
- Authentication/authorization tests
- Rate-limit tests
- Streaming tests
- Integration tests using a local fake OpenAI-compatible server
- Integration tests with Ollama when available
- Failure/timeout tests

Do not require paid cloud credentials for the default automated test suite.

---

## 26. Deliverables

Generate:

1. Complete Visual Studio solution
2. Clean project structure
3. README.md
4. Architecture documentation
5. OpenAPI/Swagger
6. Docker Compose for development dependencies
7. Sample appsettings
8. `.env.example`
9. Database migrations
10. Seed data for local providers
11. Example client requests:
    - curl
    - C#
    - JavaScript
12. Automated tests
13. Provider implementation guide
14. Security/deployment guide

---

## 27. Coding Rules

- Use async/await throughout I/O paths
- Always accept CancellationToken where appropriate
- Use typed HttpClient
- Do not create `new HttpClient()` per request
- Keep provider DTOs isolated
- Use dependency injection
- Prefer composition over inheritance
- Do not hard-code provider URLs or models
- Validate configuration on startup
- Keep API contracts versioned and stable
- Add XML comments to public extension points
- Use structured logging
- Never log API keys or secrets
- Avoid unnecessary abstractions and patterns
- Build the MVP first; advanced features may use interfaces and placeholders where implementation would otherwise block the core API

---

## 28. Initial Development Prompt

You are a senior .NET architect and backend engineer.

Build the Universal LLM Gateway API described in this document. Start with Phase 1 and produce a runnable, clean ASP.NET Core solution.

The first runnable version must support:

1. API-key authentication.
2. Provider configuration.
3. A provider abstraction.
4. Generic OpenAI-compatible provider.
5. Ollama provider.
6. LM Studio through the OpenAI-compatible provider.
7. OpenAI cloud provider behind the same abstraction.
8. GET /v1/models.
9. POST /v1/chat/completions.
10. Streaming responses.
11. Model/provider routing.
12. Usage and token logging.
13. Basic rate limiting.
14. Health checks.
15. Swagger.
16. SQLite for easy local startup, with an architecture that can switch to PostgreSQL later.
17. Unit tests and integration-test-ready provider mocks.

Use a canonical internal request/response model and provider adapters. The public API should be as OpenAI-compatible as practical.

Before adding RAG, documents, tools, Gemini, or Claude implementations, complete and verify the Phase 1 vertical slice end-to-end:

    Client
      -> API Key Auth
      -> Rate Limit
      -> Router
      -> Provider Adapter
      -> LM Studio or Ollama
      -> Stream/Response
      -> Usage Log

Generate the solution incrementally. After each major layer, ensure it compiles and explain how to run and test it.
