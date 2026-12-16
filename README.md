# Universal LLM Gateway — Phase 1 (MVP) + Phase 2 in progress

An ASP.NET Core Web API that acts as a single, provider-agnostic gateway for
LLMs — Ollama, LM Studio / any OpenAI-compatible server, OpenAI cloud, Google
Gemini, and Anthropic Claude — behind one OpenAI-compatible surface
(`/v1/chat/completions`, `/v1/models`, `/v1/embeddings`).

**Phase 1** (see `Universal_llm_gateway_plan.md`) is complete: canonical
contracts, provider adapters, routing, API-key auth, rate limiting, usage
logging, health checks, Swagger, and unit tests.

**Phase 2** work has started. Done so far:
- Gemini adapter (`LlmGateway.Providers/Gemini`) — generateContent/streamGenerateContent, tool calling, embeddings
- Anthropic adapter (`LlmGateway.Providers/Anthropic`) — Messages API, streaming, tool calling (no embeddings — Anthropic doesn't offer that API)

Still open from Phase 2 (see plan section 24): quotas, retry/circuit-breaker/fallback policies, conversation persistence, an admin UI/CRUD surface, Redis-backed distributed rate limits, OpenTelemetry dashboards, GPU monitoring. RAG, documents, and tool execution are Phase 3.

> **Note on how this was generated:** all source files were written directly
> to disk (no sandbox, no compiler in the loop), so nothing here has been
> compiled by me. Treat the first build as the real verification step — see
> "First build" below for the most likely things to fix.

---

## Solution layout

```
LLM_Venture/
  UniversalLlmGateway.sln
  Universal_llm_gateway_plan.md
  docker-compose.yml
  .env.example
  src/
    LlmGateway.Contracts/       canonical models + ILlmProvider/ILlmRouter abstractions
    LlmGateway.Domain/          EF Core entities (ApiKey, ProviderConfig, UsageRecord, ...)
    LlmGateway.Infrastructure/  GatewayDbContext, API key hashing
    LlmGateway.Providers/       OpenAI-compatible, Ollama, OpenAI, Gemini, Anthropic adapters
    LlmGateway.Application/     LlmRouter, UsageLogger
    LlmGateway.Api/             ASP.NET Core host: controllers, auth, middleware, Program.cs
    LlmGateway.Tests/           xUnit tests (provider mapping, router resolution)
```

Dependency direction: `Api → Application → {Providers, Infrastructure, Domain} → Contracts`.
No provider-specific DTO ever crosses out of `LlmGateway.Providers` — everything
above it talks in terms of `LlmChatRequest`/`LlmChatResponse`/etc.

---

## Prerequisites

- .NET 10 SDK (or the closest LTS SDK you have installed — see "First build" below)
- Optionally [Ollama](https://ollama.com) running locally for a real end-to-end test
- Visual Studio 2022 (17.11+) or `dotnet` CLI

## First build

```powershell
cd D:\Devops2022\LLM_Venture
dotnet restore
dotnet build
```

Because this was generated without a compiler in the loop, the most likely
issues on a first build are small ones — package version mismatches (NuGet
will usually suggest the closest available version) or a `TargetFramework`
that doesn't match your installed SDK. If you don't have the .NET 10 SDK,
open every `.csproj` and change:

```xml
<TargetFramework>net10.0</TargetFramework>
```

to `net9.0` or `net8.0` (whatever LTS SDK `dotnet --list-sdks` shows you have),
then `dotnet restore` again.

## Run

```powershell
cd src\LlmGateway.Api
dotnet run
```

Or open `UniversalLlmGateway.sln` in Visual Studio, set `LlmGateway.Api` as
the startup project, and press F5. Swagger UI opens at `/swagger` in
Development.

On first run the app calls `Database.EnsureCreated()` against SQLite
(`llmgateway.db` in the working directory), so there's nothing to migrate
before the first request.

---

## Configuring providers

Providers live in `appsettings.json` under `"Providers"`. Out of the box:

- `local-ollama` (Ollama, `http://localhost:11434`) — **enabled**
- `local-lmstudio` (generic OpenAI-compatible, `http://localhost:1234/v1`) — disabled, flip `Enabled: true` once LM Studio is running
- `openai-prod` (OpenAI cloud) — disabled, needs `OPENAI_API_KEY`
- `gemini-prod` (Google Gemini) — disabled, needs `GEMINI_API_KEY`
- `anthropic-prod` (Anthropic Claude) — disabled, needs `ANTHROPIC_API_KEY`

`ApiKeySecretRef` is a *name*, not a secret — the gateway resolves it from
configuration/environment at startup (`ResolveSecret` in `Program.cs`), so the
real key never sits in `appsettings.json`. Set it via user-secrets in
development or a real environment variable in production:

```powershell
dotnet user-secrets set "OPENAI_API_KEY" "sk-..." --project src\LlmGateway.Api
```

Routing aliases (`auto`, `local-fast`, `cloud-smart`, ...) are under
`"Routing:Aliases"` in the same file, and can additionally be managed at
runtime via the `ModelAliases` table (the router checks the database first,
then falls back to configuration).

---

## Bootstrapping your first API key

There's no key yet, so the very first call uses a separate shared secret
(`Admin:BootstrapKey`, already set to `dev-bootstrap-key-change-me` in
`appsettings.Development.json` — change it before deploying anywhere real):

```bash
# 1. Create an application
curl -X POST http://localhost:5080/api/admin/applications \
  -H "X-Admin-Key: dev-bootstrap-key-change-me" \
  -H "Content-Type: application/json" \
  -d '{"name":"my-first-app"}'
# -> { "id": "...", "name": "my-first-app" }

# 2. Create an API key for it (scopes default to ["llm.chat"])
curl -X POST http://localhost:5080/api/admin/applications/<id>/keys \
  -H "X-Admin-Key: dev-bootstrap-key-change-me" \
  -H "Content-Type: application/json" \
  -d '{"scopes":["llm.chat","llm.embeddings"],"local_only":false}'
# -> { "api_key": "gw_live_...", "key_prefix": "gw_live_ab1", ... }
```

The `api_key` is shown exactly once — the database only ever stores its
SHA-256 hash (`LlmGateway.Infrastructure.Auth.ApiKeyHasher`).

---

## Calling the gateway

### curl

```bash
curl http://localhost:5080/v1/models \
  -H "Authorization: Bearer gw_live_..."

curl http://localhost:5080/v1/chat/completions \
  -H "Authorization: Bearer gw_live_..." \
  -H "Content-Type: application/json" \
  -d '{
        "model": "auto",
        "messages": [{"role": "user", "content": "Say hi in five words."}],
        "stream": false
      }'
```

Streaming (Server-Sent Events, same shape as OpenAI):

```bash
curl -N http://localhost:5080/v1/chat/completions \
  -H "Authorization: Bearer gw_live_..." \
  -H "Content-Type: application/json" \
  -d '{"model":"auto","messages":[{"role":"user","content":"Count to 5"}],"stream":true}'
```

### C#

```csharp
using var http = new HttpClient { BaseAddress = new Uri("http://localhost:5080") };
http.DefaultRequestHeaders.Authorization = new("Bearer", "gw_live_...");

var response = await http.PostAsJsonAsync("/v1/chat/completions", new
{
    model = "auto",
    messages = new[] { new { role = "user", content = "Say hi in five words." } },
});

Console.WriteLine(await response.Content.ReadAsStringAsync());
```

### JavaScript

```javascript
const response = await fetch("http://localhost:5080/v1/chat/completions", {
  method: "POST",
  headers: {
    Authorization: "Bearer gw_live_...",
    "Content-Type": "application/json",
  },
  body: JSON.stringify({
    model: "auto",
    messages: [{ role: "user", content: "Say hi in five words." }],
  }),
});

console.log(await response.json());
```

The public request/response bodies are OpenAI-compatible, so most existing
OpenAI SDKs work unmodified if you point `base_url` at this gateway and use
a `gw_...` key in place of an OpenAI key.

---

## Running the tests

```powershell
dotnet test
```

`LlmGateway.Tests` covers:

- `OpenAiCompatibleProviderTests`, `GeminiProviderTests`, `AnthropicProviderTests` — wire-format mapping and error handling against a faked `HttpMessageHandler` (no real network calls, no paid credentials required — see plan section 25).
- `LlmRouterTests` — alias/override resolution and `local-only` enforcement, against a real SQLite-in-memory `GatewayDbContext`.

---

## Endpoints implemented in this Phase 1 slice

| Method | Path | Auth | Notes |
|---|---|---|---|
| GET | `/v1/models` | API key | aggregates `GetModelsAsync` across all enabled providers |
| POST | `/v1/chat/completions` | API key, `llm.chat` scope | streaming (`stream: true`) and non-streaming |
| POST | `/v1/embeddings` | API key, `llm.embeddings` scope | requires explicit `"provider"` for now |
| GET | `/api/health` | none | per-provider health summary |
| GET | `/api/providers` | API key | configured providers + capabilities, no secrets |
| POST | `/api/admin/applications` | `X-Admin-Key` | bootstrap only |
| POST | `/api/admin/applications/{id}/keys` | `X-Admin-Key` | bootstrap only, shows plaintext key once |
| GET | `/health/live` / `/health/ready` | none | process liveness / dependency readiness |

## What's deliberately *not* here yet (see plan, Phases 2–4)

- Quotas, circuit breakers/retry policies, Redis-backed distributed rate limits
- Conversation persistence, RAG, document ingestion, tool/function execution
- A real admin UI/CRUD surface for `Providers`/`ModelAliases` (currently
  edited via `appsettings.json` or directly in the database)
- Database migrations (still uses `EnsureCreated()`; switch to
  `dotnet ef migrations add InitialCreate` once the schema stabilizes)
- Anthropic embeddings (not offered by Anthropic's API — `CreateEmbeddingsAsync` throws `NotSupportedException` with a clear message; route embeddings to OpenAI/Gemini/a local provider instead)

## Security notes

- Provider API keys are never stored in the database — only a
  `ApiKeySecretRef` *name*, resolved from configuration/environment at
  startup (`Program.cs` → `ResolveSecret`).
- Gateway API keys are stored as SHA-256 hashes only; the plaintext is
  returned exactly once, at creation.
- Don't expose this gateway directly to the internet — see plan section 19
  (LAN/VPN, reverse proxy, Tailscale/WireGuard, TLS in front of it).
