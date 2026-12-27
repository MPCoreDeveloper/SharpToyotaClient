# Phase 0 — Research & Decisions

**Feature**: 001-toyota-dashboard | **Date**: 2026-12-27

## R1. Target framework and language version

**Decision**: `net11.0` with `<LangVersion>15.0</LangVersion>` in a repository-level
`Directory.Build.props`, SDK pinned to `11.0.101` in `global.json` (`rollForward: latestFeature`).

**Rationale**: The user explicitly asked for C# 15 / .NET 11; SDK 11.0.101 is installed and
`mcr.microsoft.com/dotnet/{sdk,aspnet}:11.0` manifests exist. Pinning the language version keeps
builds deterministic across machines, matching how SharpCoreDB pins `15.0`.

**Alternatives rejected**: multi-targeting `net10.0;net11.0` (doubles build time and test matrix for
no user-visible benefit), `LangVersion=preview` (moves with the SDK, not reproducible).

## R2. UI technology

**Decision**: ASP.NET Core Blazor Web App, interactive **server** render mode, component-based pages
with a single `app.css` (no Bootstrap, no Tailwind build, no npm).

**Rationale**: The dashboard runs in one container next to an embedded database — Blazor Server gives
real-time updates over SignalR, no WASM download, no API layer to duplicate, and no Node toolchain in
the Docker image. Charts are server-rendered inline SVG so a strict CSP needs no `unsafe-eval`.

**Alternatives rejected**: Blazor WASM (duplicates API surface, needs an authenticated JSON backend),
Razor Pages/MVC (no live updates without hand-written JS), minimal API + JS SPA (JS build pipeline,
worse CSP story).

## R3. Security hardening

**Decision**: `SafeWebCore` 1.9.1 with the `SecurePresets.BlazorWebSocket()` profile, nonce-based CSP,
`MapSafeWebCoreDiagnostics()` only outside production.

**Rationale**: SafeWebCore is an MPCoreDeveloper module the user asked to reuse; its Blazor preset
already allows `ws:`/`wss:` for SignalR and requires nonces, which keeps the A+ rating attainable.

**Alternatives rejected**: hand-written header middleware (reinvents a tested module), ASP.NET Core
`UseHsts`-only (no CSP).

## R4. Persistence

**Decision**: `SharpCoreDB` 2.3.21, single encrypted `.scdb` file, one `IDatabase` instance created at
startup and shared behind a `SemaphoreSlim` gate in `DashboardDatabase`.

**Rationale**: SharpCoreDB is the user's own database, gives AES-256-GCM at rest without native
dependencies, and integrates through `services.AddSharpCoreDB()` + `DatabaseFactory.Create(path, pwd)`.
A single gate avoids concurrent-writer surprises on a single-file store while keeping throughput far
above the one-write-per-5-minutes workload.

**Alternatives rejected**: SQLite (no encryption without SQLCipher binaries), PostgreSQL container
(defeats the "one container + one volume" deployment), SharpCoreDB Server (unneeded process for a
single-consumer workload).

## R5. Home Assistant integration

**Decision**: MQTT discovery through `MQTTnet` 5.2.0 — retained config topics under
`homeassistant/<component>/toyota_<vin>/<object>/config`, retained state topics under
`toyota/<vin>/...`, availability with broker Last-Will.

**Rationale**: Discovery requires zero YAML on the HA side and works with the Mosquitto add-on that
most self-hosters already run. MQTTnet 5 exposes `MqttClientFactory` / `CreateMqttClient()`; the
connection wrapper isolates that API. Command topics are subscribed only when remote control is
enabled.

**Alternatives rejected**: custom Python integration (second runtime, second language), HA REST
`command_line` sensors (polling, no discovery), webhooks (needs HA-side automations).

## R6. Authentication model

**Decision**: Cookie authentication with a single password (`DASHBOARD_PASSWORD`), off when the
variable is unset. `/healthz` stays anonymous; the JSON API requires authentication when a password
is configured.

**Rationale**: Matches the reference project ("no login on a trusted network, accounts optional")
without building a user store. SharpCoreDB.Identity is available if multi-user support is needed
later; it is deliberately out of scope for v1 (YAGNI).

## R7. Data freshness vs. vehicle battery

**Decision**: default poll interval 5 minutes reading cached gateway data; no remote "wake" during
background polling; wake only on an explicit user action or `?wake=true`.

**Rationale**: The library documents that waking a parked car drains the 12V battery and that Toyota
rate-limits aggressive polling. A five-minute cache read plus manual refresh is the safe default.

## R8. Testing strategy

**Decision**: xUnit v3 offline tests. Pure functions (`SnapshotMapper`, `TripMapper`,
`HomeAssistantDiscovery`, `CsvExporter`) are tested directly; repositories are tested against a
temporary `.scdb` file created per test fixture.

**Rationale**: No Toyota credentials in CI, no network flakiness, and the SharpCoreDB local package is
already cached so tests run offline.

## R9. Container and add-on packaging

**Decision**: multi-stage `Dockerfile` (`sdk:11.0` build → `aspnet:11.0` runtime), non-root `app` user,
`ASPNETCORE_HTTP_PORTS=8080`, `HEALTHCHECK` on `/healthz`, `docker-compose.yml` with `./data:/data`
and an `env_file`, plus the root `toyota_dashboard/` add-on folder (`config.yaml`, `README.md`) that runs the same
image.

**Rationale**: One image serves Docker, compose and HA OS; the add-on manifest only adds options that
map onto the same environment variables.
