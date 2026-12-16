# Universal LLM Gateway — Project Analysis & Proposal

Date: 2026-12-15 · Scope: analysis of the current repo + proposal to reach the goal
("a local LLM provider wrapper speaking to ChatGPT/GPT/Grok-or-Groq/Gemini/free
models, plugged in as a provider for DeepSeek Harness, LM Studio and Ollama, so we
can chat-and-code from LM Studio, DeepSeek Harness, and Cline").

---

## 1. What already exists (verified, not assumed)

The repo is **not empty** — it already contains most of the "wrapper":

| Layer | State | Evidence |
|---|---|---|
| Solution | 6 projects + sample console, ASP.NET Core, `net10.0` | `UniversalLlmGateway.sln` |
| Build | **Succeeds** — 0 errors, 13 warnings | verified `dotnet build` this session |
| Tests | **13/13 pass** in ~1 s | verified `dotnet test` this session |
| Provider adapters | Ollama, OpenAI, generic OpenAI-compatible, Gemini, Anthropic | `src/LlmGateway.Providers/*` |
| Public surface | `/v1/models`, `/v1/chat/completions` (SSE streaming), `/v1/embeddings`, admin bootstrap, health, Swagger | `src/LlmGateway.Api/Controllers/*` |
| Auth | gateway API keys stored as SHA-256 hashes, scopes (`llm.chat`, `llm.embeddings`), fixed-window rate limiting | `Api/Auth`, `Api/Program.cs` |
| Routing | provider override → `provider/model` syntax → DB aliases → config aliases → model probing → default fallback, plus hard `LocalOnly` enforcement | `Application/Routing/LlmRouter.cs` |
| Usage logging | per-request token/duration/error rows in SQLite | `Application/Usage` |
| DSH integration | **already wired**: the desktop profile has a custom `lmstudio` provider (`openai-completions` → `http://localhost:1234/v1/`) and the default agent model is `qwen/qwen4-35b-a3b` from it — i.e. *this very conversation* runs through that route | `C:\Users\munawar\.dsh\profiles\desktop\cordis.patch.yml` |
| Helper scripts | bootstrap key, health check, streaming chat test | `scripts/*.ps1` |

Architecture is sound: `Api → Application → {Providers, Infrastructure, Domain} → Contracts`,
no provider DTO leaks upward, canonical `LlmChatRequest/Response` in between.

### The key architectural fact

**LM Studio and Ollama are providers (servers), not chat clients.** They cannot
"consume" the gateway as an external provider — LM Studio's chat UI only talks to
locally loaded models, and Ollama has no client mode at all. The correct topology
is:

```
  Chat clients (consumers)            Universal LLM Gateway            Upstream providers
  ──────────────────────────           ───────────────────────           ──────────────────
  DeepSeek Harness   ──┐               OpenAI-compatible surface        Ollama        (local)
  Cline (VS Code)     ──┼──►  /v1/chat/completions      ──►  LM Studio     (local)
  LM Studio UI (own    │        /v1/models                   OpenAI/GPT      (cloud)
  local models only)   │        /v1/embeddings               Gemini          (cloud)
  any OpenAI SDK app  ──┘        API-key auth                 Anthropic       (cloud)
                                  routing aliases               Groq/Grok/OpenRouter (free tiers)
                                  rate limiting, usage logs
```

So "chat from LM Studio / Ollama" means: those apps *serve* models that the gateway
routes **to**; the actual typed chatting happens in DSH and Cline (or any
OpenAI-compatible client) pointed at the gateway. That satisfies the goal as long
as everyone understands LM Studio/Ollama sit on the provider side.

---

## 2. Gaps found (ranked by impact on the goal)

1. **Streaming drops tool-call deltas.** `ChatCompletionsController.StreamResponseAsync`
   forwards only `delta.content`; tool calls never appear in SSE chunks. Cline is a
   tool-calling agent and streams by default — this breaks Cline-driven code writing
   against cloud models that emit tool calls. **Fix: pass through tool-call deltas.**
2. **"grop" is ambiguous** — Grok (xAI, `https://api.x.ai/v1`) or Groq
   (`https://api.groq.com/openai/v1`)? Both are OpenAI-compatible, so both are
   **config-only** via the existing generic adapter — no new adapter code either way.
3. **"Free models" needs a source decision.** Candidates, all config-only through
   the generic OpenAI-compatible adapter: OpenRouter `:free` tier models, Groq free
   tier, Gemini free tier (already have a Gemini adapter), plus the local Ollama /
   LM Studio models already configured. A small "free-models preset" file would make
   this one-line-per-model to enable.
4. **DSH client compat flags.** DSH's pi-ai sends `max_completion_tokens` for
   reasoning models and may use the `developer` role; the gateway accepts
   `max_tokens` and passes roles through as-is. When pointing DSH at the gateway we
   must set `compat.supportsDeveloperRole: false` and `compat.maxTokensField:
   max_tokens` (documented in DSH's providers guide). Same care for Cline's request
   shape during smoke tests.
5. **Vulnerable package (advisory-level).** `SQLitePCLRaw.lib.e_sqlite3` 2.1.10
   has a known high-severity advisory (GHSA-2m69-gcr7-jv3q) → bump to 2.1.11+.
6. **5× CA2024 warnings** (`reader.EndOfStream` in async methods) across all
   streaming providers + the sample — cosmetic but trivial to fix correctly.
7. **Config smell:** `appsettings.json` sets Ollama `BaseUrl: http://dev2030:11434`
   while the README/scripts say `localhost:11434`. Confirm what `dev2030` is
   (another machine? typo?) — routing aliases all point at `local-ollama`.
8. **Sandbox note for this workspace:** the DSH sandbox blocks outbound network and
   testhost spawns, so `dotnet restore/build/test` need the escalation approval here.
   Packages are now cached in `D:\Development\LLM_Venture\.nuget-packages`, so
   repeat builds are cheap once approved.

Not gaps, but Phase-2 plan items still open per the README: quotas, retry /
circuit-breaker / fallback, conversation persistence, admin CRUD UI, Redis limits,
OpenTelemetry, GPU monitoring. RAG/documents/tool-execution remain Phase 3.

---

## 3. Proposal — three short phases

### Phase 1 — Make it real end-to-end (≈1 session)
- [x] Build verified (0 errors), tests 13/13 green — done this session.
- [ ] Bump `SQLitePCLRaw` (clears NU1903), fix 5× CA2024 → warnings ≈ 0.
- [ ] Wire **DSH → gateway**: add a `universal-gateway` custom provider in the
      desktop profile (`api: openai-completions`,
      `baseURL: http://localhost:5080/v1`, compat flags from §2.4), with models
      named after gateway aliases (`auto`, `local-fast`, `cloud-smart`, …).
- [ ] Wire **Cline → gateway**: Cline's "OpenAI Compatible" provider,
      base URL `http://localhost:5080/v1`, key = bootstrapped `gw_live_…`.
- [ ] Fix streaming tool-call pass-through (gap #1) + add a streaming-tool test.
- [ ] Smoke matrix: DSH→gateway→{ollama, lmstudio, gemini}, Cline→gateway→{…},
      using the existing `scripts/` plus one new `scripts/Test-StreamingToolCall.ps1`.

### Phase 2 — Providers & free models (config-only, ≈half session)
- [ ] Decide "grop" (Grok vs Groq) and add provider presets:
      `groq-prod`, `grok-prod` (or both) as `OpenAICompatible` entries.
- [ ] Free-models preset file: OpenRouter `:free`, Groq free tier, Gemini free
      tier, local Ollama/LM Studio — with routing aliases like `free-fast`,
      `free-code`, `cloud-smart`.
- [ ] Confirm/fix the `dev2030` Ollama URL; decide `local-only` client keys.

### Phase 3 — Plan Phase 2 items (later, as needed)
Quotas, retry/circuit-breaker/fallback, conversation persistence, admin CRUD UI,
Redis distributed limits, OpenTelemetry dashboards, GPU monitoring.

### What I will *not* build
- A new "wrapper" from scratch — the gateway **is** the wrapper; rebuilding would
  duplicate working, tested code.
- Any claim that Ollama/LM Studio can be chat clients — they are providers; the
  clients are DSH, Cline, and any OpenAI-compatible app.

---

## 4. Decisions needed from you

1. **"grop"** = Grok (xAI), Groq, or something else?
2. **Free models** source priority: OpenRouter free / Groq free / Gemini free / local?
3. **`dev2030`** — is that the Ollama host you use, or should it be `localhost`?
4. OK to proceed with Phase 1 in this order (warnings cleanup → DSH/Cline wiring →
   streaming tool-call fix → smoke matrix)?