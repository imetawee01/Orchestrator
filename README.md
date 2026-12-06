# Employee Assistant Orchestrator

On-prem orchestrator for an employee assistant: YAML-configured agents, JWT auth, Redis quotas/sessions, SQL Server traces, SSE streaming, Admin API, OpenTelemetry metrics, and Serilog JSON logs.

Stack: **.NET 10**, Redis, SQL Server 2022 / EF Core, OpenAI-compatible router LLM (vLLM), custom tool loop (no automatic function invocation).

## Quick start (local, in-memory)

```bash
dotnet test EmployeeAssistant.Orchestrator.sln
dotnet run --project src/Orchestrator.Api
```

By default `Redis:UseInMemory` and `Persistence:UseInMemory` are `true` (no Redis/SQL required). Config loads from `./config` (or `ConfigDirectory`).

Health:

- `GET /health/live`
- `GET /health/ready` (config + Redis + SQL + router model; set `HealthChecks:SkipRouterModel=true` when the model is offline)
- `GET /metrics` (Prometheus)

## Docker Compose

Starts Redis, SQL Server 2022, mock LLM, mock agents, and the orchestrator:

```bash
docker compose up --build
```

API: `http://localhost:5080`  
Compose mounts `docker/config` (points router → `mock-llm`, agents → `mock-agents`).

Set a real JWKS in `docker/config/jwks.json` (or mount Entra keys) before issuing tokens. For local JWT tests, reuse the JWKS from integration tests / your IdP.

## Configuration

| File | Purpose |
|------|---------|
| `config/orchestrator.yaml` | Persona, models, routing limits, auth, logging, resilience |
| `config/agents.yaml` | Agent registry (endpoints, roles, examples, write flag) |
| `config/quotas.yaml` | Daily limits (`Asia/Riyadh`), per-role overrides |
| `prompts/orchestrator_system.md` | System prompt template (`{{placeholders}}`) |
| `config/jwks.json` | Local JWKS when `jwks_file` is set (air-gapped) |

Hot reload: edit YAML under the config directory; the snapshot reloads (or `POST /admin/reload`). Changes are versioned (last 20 per file).

Env placeholders in YAML: `${ENV:VLLM_API_KEY}`.

### Add an agent

1. Append an entry to `config/agents.yaml` (or `PUT /admin/agents/{name}` as `assistant_admin`).
2. Set `endpoint`, `description`, `examples`, `allowed_roles`, `writes`, timeouts.
3. Next chat turn picks it up — no restart.

### Change the prompt / persona

- Edit `prompts/orchestrator_system.md`, or `PUT /admin/prompt`.
- Persona text: `assistant` block in `orchestrator.yaml` / `PUT /admin/orchestrator`.

### Raise quotas

Edit `config/quotas.yaml` (or `PUT /admin/quotas`):

```yaml
default_daily_requests: 10
by_role:
  manager: 20
count_confirmations: false   # confirmations do not consume quota
timezone: Asia/Riyadh
```

Default sample uses **5**/day — the 6th request is rejected.

### Point the router at a GPU / vLLM endpoint

In `orchestrator.yaml`:

```yaml
models:
  router:
    base_url: http://gpu-server:8000/v1
    model: Qwen/Qwen3-14B-FP8
    timeout_s: 60
    api_key: ${ENV:VLLM_API_KEY}
routing:
  model: router
```

Restart is not required if hot reload succeeds; verify with `GET /health/ready` and `POST /admin/routing-eval`.

### Point an agent at a new endpoint

Change that agent's `endpoint` in `agents.yaml` (or Admin PUT). Circuit breaker settings live under `resilience` in `orchestrator.yaml`.

## Auth

Entra ID (or compatible) JWTs via `JwtBearer`. Configure `auth.issuer`, `auth.audience`, and either `jwks_url` or `jwks_file`. Claims: `employee_id_claim` (default `oid`), `roles_claim`, `admin_role` (default `assistant_admin`).

## Main API

| Method | Path | Notes |
|--------|------|--------|
| POST | `/v1/chat` | `?stream=true` (default) SSE; `stream=false` JSON |
| GET | `/v1/quota` | Remaining daily requests |
| DELETE | `/v1/session` | Clear conversation |
| POST | `/v1/feedback` | Rating / comment / corrected answer |
| * | `/admin/*` | Config CRUD, versions, rollback, agent test, routing-eval |

## Routing evaluation

Against a **real** vLLM (or mock) using cases in `tests/routing_eval.yaml` plus each agent's `examples`:

```bash
dotnet run --project src/Orchestrator.Eval -- --model router --config ./config --cases ./tests/routing_eval.yaml
```

Prints first-tool and full-chain accuracy overall and per agent. Also available as `POST /admin/routing-eval`.

## Load test (k6)

Burst of **37** concurrent chats (10 routing-only, 12 ticket, 15 knowledge):

```bash
k6 run -e BASE_URL=http://127.0.0.1:5080 -e ORCH_TOKEN=<jwt> load/burst.js
```

Reports p50/p95 for total latency and time-to-first-token.

## Observability

- **Metrics:** `orch_requests`, `orch_request_latency_ms`, `orch_time_to_first_token_ms`, `orch_agent_latency_ms`, `orch_tool_calls`, quota/in-flight rejections, LLM tokens, circuit breaker gauge, config version.
- **Logs:** Serilog compact JSON; chat scopes include `turn_id`, `session_id`, `employee_key` (HMAC), never raw employee IDs.

## Project layout

```
src/Orchestrator.Api|Core|Infrastructure|Eval
tests/Orchestrator.UnitTests|IntegrationTests|Mocks|routing_eval.yaml
config/  prompts/  load/burst.js  docker/config/
```

## License

Internal / on-prem use per your organization.
