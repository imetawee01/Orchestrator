# Employee Assistant Orchestrator — publish package v1.1

IIS / on-prem package with **API**, **web console**, **YAML configs**, and **docs**.

## What’s included

| Area | Contents |
|------|----------|
| API | `Orchestrator.Api.exe` + dependencies (win-x64, framework-dependent, .NET 10) |
| Web | `wwwroot/` — Chat, Model, Agents, Quotas, Prompt, Logs, API keys, Access |
| Access | Users, groups, **per-group features**, password reset |
| Config | `config/` (`orchestrator.yaml`, `agents.yaml`, `quotas.yaml`, JWKS) |
| Prompt | `prompts/orchestrator_system.md` |
| Docs | `docs/Orchestrator-API-Guide-EN-AR.pdf`, `knowledgeCurl.md`, `ticketsCurl.md` |
| Data | `data/` — feedback JSONL path (created on first write) |

## Requirements

- Windows Server with **IIS** + **ASP.NET Core Hosting Bundle for .NET 10**
- SQL Server reachable from the app host
- Outbound HTTPS to your LLM / agent endpoints (see `config/agents.yaml`)

## Before first start

1. Edit **`appsettings.Production.json`** (and/or `appsettings.json`):
   - `ConnectionStrings:SqlServer` — replace `YOUR_USER` / `YOUR_PASSWORD`
   - `Tracing:PseudonymHmacKey` — set a strong secret
2. Confirm **`config/agents.yaml`** endpoints and API keys for your environment.
3. Optional: set `Auth:EnsureTempAdmin` to `false` after you create a real admin, and change the seed password.

## Default admin (temp)

With `EnsureTempAdmin: true` (current package default):

- Username: `admin`
- Password: `TempAdmin123!`

Change this before exposing the site beyond a trusted network.

## IIS deploy

1. Copy this folder to the server (e.g. `C:\inetpub\orch-v1.1`).
2. Create an IIS site / application pointing at that folder.
3. App pool: **No Managed Code**, identity that can read the folder and connect to SQL.
4. Grant write permission on `logs\`, `data\`, and `config\` (JWKS / signing key updates).
5. Browse the site; health: `GET /health/live`.

`Persistence:MigrateOnStartup: true` applies EF migrations on boot (including **Groups.Features**).

## Features (Access → Groups)

Assign features per group. Members get the **union** of their groups’ features.  
`orchestrator.admin` always has every feature.

Available features: `chat`, `logs`, `model`, `agents`, `quotas`, `prompt`, `api`, `access`.

**Important after upgrade:** existing groups start with **no features** until you edit them. Grant at least **Chat** (and **Access** for admins) or users will see “No features assigned”.

## Sign-in

Users can sign in with **username** or **work email** (employee id).

## Package version

- **v1.1** — Access UI (modals/tables), group features enforcement, email login, API keys, agent email integration, API guide PDF.
