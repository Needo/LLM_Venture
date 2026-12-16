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
- [x] Build verified (0 errors), tests 13/13 green — done 2026-12-15.
- [x] Bump `SQLitePCLRaw` (clears NU1903), fix 5× CA2024 → **build now 0 warnings, 0 errors** (2026-12-16).
- [x] Fix streaming tool-call pass-through (gap #1): providers now normalize
      tool-call deltas (OpenAI fragments pass through with wire index; Anthropic
      `tool_use`/`input_json_delta` accumulated; Gemini `functionCall` parts and
      Ollama `tool_calls` mapped with synthesized ids/indexes; controller emits
      OpenAI-shaped `delta.tool_calls` with stable indexes). +3 tests
      (`StreamingToolCallTests`) — one immediately caught an off-by-one in the
      Gemini mapping, now fixed. Suite: 16 tests. (2026-12-16)
- [x] Gateway **running and smoke-tested end-to-end** (2026-12-16):
      `/v1/models` → 10 Ollama models; non-streaming + streaming chat via
      alias `local-fast` → gemma3:1b confirmed; API key bootstrapped to
      `scripts\.gateway-api-key.txt`.
- [x] Wiring guide written: `docs/CLIENT-WIRING.md` (exact DSH GUI steps,
      Cline config values, LM Studio token enablement, cloud-key table).
- [ ] **User action (≈2 min):** add the `universal-gateway` custom provider in
      DSH Settings → Models (guide §1), then pick a model and chat.
- [ ] **User action:** configure Cline per guide §2; verify a tool-calling
      round-trip against `local-code` (qwen2.5-coder) or a cloud model.
- [ ] Enable `local-lmstudio` once `LMSTUDIO_API_KEY` exists (guide §3).

### Verified end-to-end 2026-12-16 (round 2)
- **Native tool calling works through the gateway → Ollama:** `qwen3.5:latest`
  (alias `auto`) returns structured `tool_calls` (id, name,
  `{"city":"London"}`, index 0). `qwen2.5-coder:latest` instead mimics tool
  calls as plain text — its Ollama template lacks native tool support. Cline
  should use `auto` locally; cloud models for heavier agent loops.
- **`/v1/models` now lists routing aliases** (DB-managed first, then config;
  owned_by `gateway-routing`), so DSH discovery and Cline can use `auto`,
  `local-fast`, … directly as model ids.
- Gateway kept running as a background job for client wiring tests.

### Environment facts verified 2026-12-16
- Ollama **is running** at `localhost:11434` (and `dev2030:11434` resolves to the
  same host — same model list). Models present include every alias target:
  `gemma3:1b`, `qwen3.5:latest`, `gpt-oss:20b`, `qwen2.5-coder:latest`, plus
  `mistral:latest`, `codellama:7b`, `deepseek-coder:6.7b`, `phi3:latest`,
  `qwen2-math:7b`, `gemma4:latest`.
- LM Studio **is running** at `localhost:1234` but requires a Bearer token
  (HTTP 401 without one). The DSH profile already references `LMSTUDIO_API_KEY`;
  the gateway's `local-lmstudio` provider needs the same key via
  `ApiKeySecretRef`/env before it can list models.
- Loopback networking works from the sandbox; only outbound internet is blocked
  (hence the escalation approvals for NuGet restore/test runs).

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