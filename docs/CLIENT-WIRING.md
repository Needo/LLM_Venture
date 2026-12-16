# Client wiring guide — Universal LLM Gateway

How to point each client at the gateway so you can chat-and-code from all of them.
Verified working 2026-12-16: gateway at `http://localhost:5080`, API key
bootstrapped to `scripts\.gateway-api-key.txt` (prefix `gw_live_cda8…`),
Ollama route confirmed end-to-end in both streaming and non-streaming modes.

```
 DSH (Settings→Models) ──┐
 Cline (VS Code)         ──┼──►  http://localhost:5080/v1  (Bearer gw_live_…)
 any OpenAI SDK app      ──┘            │
                                        ▼
                     local-ollama ✔ (enabled, verified)
                     local-lmstudio ✖ (needs LMSTUDIO_API_KEY, see §3)
                     openai-prod / gemini-prod / anthropic-prod ✖ (need keys)
```

## 1. DeepSeek Harness → gateway (≈2 min, in the GUI)

The sanctioned path keeps the key in DSH's write-only credential store
(`.credentials.yaml`), never in a config file:

1. Open **Settings → Models** (Web GUI).
2. **Add model provider** → switch the card to **Custom model API**.
3. Fill in:
   - **Provider ID:** `universal-gateway` (lowercase + hyphens; permanent once saved)
   - **Display name:** Universal LLM Gateway
   - **Base URL:** `http://localhost:5080/v1`
   - **API protocol:** OpenAI Chat Completions (`openai-completions`)
   - **API key:** the contents of `scripts\.gateway-api-key.txt`
4. Under **Model catalog**, choose **Fetch available models** — the gateway's
   `/v1/models` answers with your Ollama models **plus the routing aliases**
   (`auto`, `local-fast`, `local-large`, `local-code`, `local-vision`,
   `cloud-smart`, `cloud-gemini`, `cloud-claude`, owned_by `gateway-routing`),
   so aliases are tickable like any model.
5. Save, then pick a `universal-gateway` model in the composer.

**If the gateway refuses DSH's requests** (it shouldn't — the gateway accepts
`max_tokens` and plain `user` roles), add the compat switches from the DSH
providers guide on the route in
`C:\Users\munawar\.dsh\profiles\desktop\cordis.patch.yml`:

```yaml
compat:
  supportsDeveloperRole: false
  maxTokensField: max_tokens
```

Notes:
- Provider ID is permanent (requests, sessions, and credential references use
  it). Renaming = delete + re-add.
- Model changes take effect on the next request; no restart needed.
- The existing `lmstudio` route in your profile is untouched — this is additive.

## 2. Cline (VS Code) → gateway

Cline supports OpenAI-compatible endpoints natively:

1. Cline panel → settings (gear) → **API Provider: OpenAI Compatible**.
2. **Base URL:** `http://localhost:5080/v1`
3. **API Key:** the contents of `scripts\.gateway-api-key.txt`
4. **Model ID:** use **`auto`** for local work — verified 2026-12-16: it routes
   to Ollama `qwen3.5:latest`, which returns **native structured `tool_calls`**
   through the gateway (id + name + `{"city":"London"}` arguments). Avoid
   `local-code` (`qwen2.5-coder:latest`) for Cline tool loops: its Ollama chat
   template lacks native tool support, so the model *mimics* tool calls as plain
   text (verified) and Cline would never see a structured call.
5. Cline sends `tools` + streams: the gateway passes tool-call deltas through in
   OpenAI shape (`delta.tool_calls` with stable indexes) — verified end-to-end
   against `qwen3.5:latest`; streaming tool-call translation is unit-tested.

## 3. LM Studio and Ollama — provider side, not clients

These two *serve* models; they don't consume the gateway.

- **Ollama** — already wired as provider `local-ollama` (enabled, verified:
  10 models visible through `/v1/models`, chat + streaming confirmed).
  `appsettings.json` points at `http://dev2030:11434`, which resolves to this
  same host — harmless, but `http://localhost:11434` is the portable spelling.
- **LM Studio** — the gateway has a `local-lmstudio` provider entry, disabled,
  with no key. LM Studio's server requires a Bearer token (verified: 401
  without one). To enable:
  1. Get the token: LM Studio → Developer/Server tab shows the API token
     (or disable token auth in its server settings).
  2. Set it as an environment variable the gateway can resolve:
     `setx LMSTUDIO_API_KEY "<token>"` (then restart the gateway), and set the
     provider's `ApiKeySecretRef` to `LMSTUDIO_API_KEY` and `Enabled: true`
     in `src\LlmGateway.Api\appsettings.json`.
  3. Restart the gateway; `/v1/models` will then include LM Studio models.
- **Chatting "from LM Studio"** means its own chat UI over its locally loaded
  models — that path never touches the gateway and works as-is.

## 4. Cloud providers (ChatGPT / Gemini / free tiers)

All disabled until keys exist; each is one env var + one `Enabled: true` flip:

| Provider | Env var (secret ref) | Notes |
|---|---|---|
| `openai-prod` | `OPENAI_API_KEY` | ChatGPT models (gpt-4o etc.) |
| `gemini-prod` | `GEMINI_API_KEY` | Has a free tier |
| `anthropic-prod` | `ANTHROPIC_API_KEY` | No embeddings API (by design) |
| Groq / Grok / OpenRouter-free | *(pending decision)* | All OpenAI-shaped → reuse the `OpenAICompatible` adapter type, config-only |

Set secrets via `dotnet user-secrets` (dev) or real environment variables
(production) — the gateway resolves `ApiKeySecretRef` names through
`IConfiguration` then the process environment (`Program.cs → ResolveSecret`).

## 5. Verification checklist

- [x] `GET /v1/models` → 10 Ollama models **+ 8 routing aliases**
      (`auto`, `local-fast`, `local-large`, `local-code`, `local-vision`,
      `cloud-smart`, `cloud-gemini`, `cloud-claude`; owned_by `gateway-routing`)
- [x] `POST /v1/chat/completions` non-streaming, alias `local-fast` → gemma3:1b
- [x] `POST /v1/chat/completions` streaming (SSE) → tokens arrive live
- [x] Alias `auto` → qwen3.5:latest round-trip ("pong"), gateway restarted
      on the fresh binary 2026-12-16
- [x] Native `tool_calls` end-to-end: `auto` → qwen3.5:latest returns
      structured tool calls (id, name, `{"city":"London"}`)
- [x] Unit suite 16/16, build 0 warnings / 0 errors
- [ ] DSH: custom provider added, model picked, a chat round-trips
- [ ] Cline: tool-calling round-trip against `auto` (qwen3.5) or a cloud model
- [ ] LM Studio provider enabled → its models appear in `/v1/models`
- [ ] Cloud keys configured → `cloud-smart` / `cloud-gemini` aliases answer