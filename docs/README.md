# Documentation

Everything about the client library and the EV-first dashboard. New here? Start with the
[Dutch manual](MANUAL.md), the [English manual](MANUAL-EN.md), or the root [README](../README.md).

## Start here

| Document | What it covers |
|----------|----------------|
| [Manual (Dutch)](MANUAL.md) | Complete installation and user guide, with the bZ4X as example |
| [Manual (English)](MANUAL-EN.md) | Complete English installation and user guide |
| [Manual PDF (Dutch)](SharpToyotaDashboard-Manual-1.8.0.pdf) | Printable Dutch manual (generated) |
| [Manual PDF (English)](SharpToyotaDashboard-Manual-EN-1.8.0.pdf) | Printable English manual (generated) |
| [Getting started](GETTING_STARTED.md) | Client library: install, configure, first API call |
| [Dashboard](DASHBOARD.md) | Pages, EV energy model, architecture choices, JSON API |
| [Dashboard architecture](DASHBOARD-ARCHITECTURE.md) | Components, data flow, schema, threading, caching |
| [Dashboard API](DASHBOARD-API.md) | All HTTP endpoints with request/response examples |
| [Configuration](CONFIGURATION.md) | Environment variables, app options, Settings precedence |
| [Docker](DOCKER.md) | Published image, compose, Home Assistant app, backup, upgrades |
| [Home Assistant](HOME_ASSISTANT.md) | MQTT discovery, entities, JSON dump, input topics, automations |
| [SharpCoreDB](SHARPCOREDB.md) | Why the dashboard is the reference SharpCoreDB app: encryption, the vector engine for similar trips, and the engine issues we reported |
| [Native SharpCoreDB](SHARPCOREDB-NATIVE.md) | Measured on 2.3.21 (vector follow-ups re-verified on 2.3.22): what the native dialect and API offer beyond the SQLite compatibility surface, and the order in which this dashboard adopts them |
| [Troubleshooting](TROUBLESHOOTING.md) | Symptom → cause → fix, logs and diagnostics |
| [Development](DEVELOPMENT.md) | Build, tests, local run, manual PDFs, container publishing |
| [Architecture (library)](ARCHITECTURE.md) | Client library design and authentication flow |
| [API reference (library)](API.md) | `IMyToyotaClient` methods and models |

## EV-first summary

- Fuel/ICE fields are intentionally absent from the dashboard, API, CSV and MQTT.
- Toyota exposes SOC/range/charging status but **no kWh counters**; the dashboard derives energy from
  the usable battery capacity.
- Charging loss is **measured** with a wallbox counter or manual reading, otherwise **estimated** and
  labelled as such.
- Per-vehicle EV profiles (bZ4X 2022–2024 1-/3-phase, 2025+ 57.7/73.1 kWh, Touring 74.7 kWh and
  C-HR+ 57.7/77 kWh) supply usable/gross capacity, reference consumption and AC/DC power.
- The Energy page shows sessions, AC/DC loss, an energy budget, charging curves, monthly battery health
  and a live ETA to 80%/100%.

## Regenerating the manual

```powershell
python scripts/build-manual.py              # Dutch
python scripts/build-manual.py --language en # English
# or
.\scripts\build-manual.ps1
```

Requirements: Python 3 with `markdown`, `pypdf`, `fpdf2`, and Chrome/Edge. The script writes
`docs/manual.html` / `docs/manual-en.html` and
`docs/SharpToyotaDashboard-Manual-<version>.pdf` / `docs/SharpToyotaDashboard-Manual-EN-<version>.pdf`,
including a table of contents with page numbers and a footer on every page.

## Documentation conventions

- Repository docs are English; the end-user manual exists in Dutch and English.
- Every configuration value in the manual/Configuration must also exist in code or compose/add-on.
- API examples use `VIN` and `SESSION_ID` placeholders.
- When behaviour changes, update the CHANGELOG, the relevant doc and the manual source in the same PR.
