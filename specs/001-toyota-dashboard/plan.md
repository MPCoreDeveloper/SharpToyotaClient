# Implementation Plan: .NET 11 Toyota Dashboard

**Branch**: `001-toyota-dashboard` | **Date**: 2026-12-27 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/001-toyota-dashboard/spec.md`

## Summary

Upgrade `SharpToyotaClient` from .NET 10/C# 14 to .NET 11/C# 15, then add a new
`SharpToyotaClient.Dashboard` ASP.NET Core application that renders a modern Blazor (interactive
server) UI from data cached in an encrypted SharpCoreDB file, hardens itself with SafeWebCore
(A+ headers, CSP nonce, Blazor/WebSocket preset), publishes Home Assistant MQTT discovery and state
topics, and ships as a single non-root Linux container with `docker-compose.yml` and a Home
Assistant add-on definition.

## Technical Context

**Language/Version**: C# 15 on .NET 11 (`net11.0`), SDK 11.0.101 pinned in `global.json`

**Primary Dependencies**:
- `SharpToyotaClient` (this repo, project reference)
- `SafeWebCore` 1.9.1 (security headers, CSP nonce, Blazor preset, diagnostics)
- `SharpCoreDB` 2.3.21 (embedded encrypted single-file database)
- `MQTTnet` 5.2.0 (Home Assistant discovery + state publishing)
- `Microsoft.Extensions.*` 11.0.1, `System.IdentityModel.Tokens.Jwt` 8.22.0

**Storage**: SharpCoreDB single encrypted file (`/data/toyotaclient.scdb`, AES-256-GCM at rest);
schema created at startup by `DashboardDatabase` behind one process-wide gate.

**Testing**: xUnit v3 — existing `SharpToyotaClient.Tests` upgraded to `net11.0`, plus new
`SharpToyotaClient.Dashboard.Tests` covering mapping, repositories, HA payloads and CSV export.
No live Toyota calls in tests.

**Target Platform**: Linux containers (amd64/arm64), .NET 11 ASP.NET Core runtime; Raspberry Pi,
NAS or Home Assistant OS add-on.

**Project Type**: Library + web application in one container.

**Performance Goals**: status page < 300 ms p95 with 10 000 snapshots; one Toyota API round per
polling cycle per vehicle; idle memory < 200 MB.

**Constraints**: strict CSP with no inline script/CDN, no JS build pipeline, no secrets in logs or
image, UI degrades gracefully when Toyota API or MQTT is offline.

**Scale/Scope**: one Toyota account, 1–5 vehicles, optional single dashboard password, 5 Blazor
pages, ~35 new source files, infrastructure + docs.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Gate | Status | Notes |
|------|--------|-------|
| Library remains independently usable | PASS | Dashboard only consumes `IMyToyotaClient`; library gains no dashboard knowledge. |
| Reuse MPCoreDeveloper modules | PASS | SafeWebCore (headers/CSP), SharpCoreDB (storage), SharpToyotaClient (API). |
| Security by default | PASS | A+ headers, CSP nonce, encrypted DB, remote commands opt-in, optional password. |
| Testable without the network | PASS | Toyota and MQTT sit behind interfaces; logic under test is pure. |
| Deployable as one artifact | PASS | Multi-stage Dockerfile, `/data` volume, `/healthz`, HA add-on manifest. |
| No breaking change for library consumers | PASS | Public API unchanged; TFM + packages move, documented as a major version. |

## Project Structure

### Documentation (this feature)

```text
specs/001-toyota-dashboard/
|-- spec.md              # Feature specification
|-- plan.md              # This file
|-- research.md          # Phase 0 decisions
|-- data-model.md        # Phase 1 schema
|-- quickstart.md        # Phase 1 operator guide
|-- contracts/           # Phase 1 contracts
|   |-- http-api.md
|   `-- mqtt-home-assistant.md
`-- tasks.md             # Phase 2 task list
```

### Source Code (repository root)

```text
Directory.Build.props                       # net11.0, C# 15, nullable, implicit usings
global.json                                 # SDK 11.0.101
SharpToyotaClient.slnx                      # solution (src + tests)

src/SharpToyotaClient/                      # upgraded library (net11.0)
src/SharpToyotaClient.Demo.Console.App/     # upgraded console sample (net11.0)
src/SharpToyotaClient.Dashboard/            # Blazor web application
|-- Program.cs
|-- Components/      App, layout, pages (Overview, Trips, Statistics, Settings, Login, Unlock)
|-- Data/            SharpCoreDB database, schema, repositories, secret protection, master key
|-- Services/        ToyotaSession, SyncCoordinator, credential store, mappers, CSV, HA MQTT
|-- Endpoints/       /healthz and the JSON API
`-- Security/        optional cookie login

tests/SharpToyotaClient.Tests/              # upgraded (net11.0)
tests/SharpToyotaClient.Dashboard.Tests/    # NEW (offline)

Dockerfile                                  # multi-stage, non-root, health check
docker-compose.yml
toyota_dashboard/                           # Home Assistant add-on (config.yaml, README.md)
docs/DASHBOARD.md, docs/HOME_ASSISTANT.md, docs/DOCKER.md
```

**Structure Decision**: keep the existing `src/` + `tests/` layout and `.slnx` solution. The
dashboard is a sibling application project referencing the library by project reference;
infrastructure files live at the repository root so `docker build .` needs one context. The HA
add-on folder maps the same image with add-on metadata instead of duplicating code.

## Phase 0 — Research outcomes

See [research.md](./research.md). Key decisions: Blazor interactive server (no WASM, no JS build),
SafeWebCore `BlazorWebSocket` preset, SharpCoreDB embedded single file behind one process-wide gate,
MQTTnet 5 `MqttClientFactory` API with retained discovery payloads, cookie auth only when a password
is configured, SVG charts rendered server-side (CSP-safe).

## Phase 1 — Design artefacts

- [data-model.md](./data-model.md): SharpCoreDB tables, indexes and retention rules.
- [contracts/http-api.md](./contracts/http-api.md): JSON endpoints.
- [contracts/mqtt-home-assistant.md](./contracts/mqtt-home-assistant.md): topics and discovery payloads.
- [quickstart.md](./quickstart.md): operator quick start (Docker, compose, HA add-on).

## Phase 2 — Task breakdown

See [tasks.md](./tasks.md); tasks are ordered so each user story is independently demonstrable and
the build stays green after every group.

## Risks & Mitigations

| Risk | Impact | Mitigation |
|------|--------|-----------|
| SharpCoreDB single-file locking under concurrent Blazor requests | Corrupt or failed reads | One `IDatabase` instance behind a `SemaphoreSlim` gate; all access through repositories |
| MQTTnet 5 API drift | Build/runtime errors | API verified against 5.2.0 samples; publisher isolated behind `MqttConnection` |
| Toyota API rate limiting / wake penalties | Blocked account, 12V drain | Conservative default interval (5 min), wake only on manual refresh, failed cycles logged not retried in a tight loop |
| Blazor + strict CSP | Broken interactivity | SafeWebCore `BlazorWebSocket` preset allows `ws:`/`wss:` and nonce'd scripts |
| Secrets leaking into images | Credential exposure | Credentials only from environment at runtime; no appsettings secrets; `.dockerignore` excludes `data/` |

