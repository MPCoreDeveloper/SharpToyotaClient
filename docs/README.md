# Documentation

Everything about the client library and the EV-first dashboard. New here? Start with the
[manual](MANUAL.md) (Dutch, also available as a PDF) or the root [README](../README.md).

## Start here

| Document | What it covers |
|----------|----------------|
| [Manual (Dutch)](MANUAL.md) | Complete installation and user guide, with the bZ4X as example |
| [Manual PDF](SharpToyotaDashboard-Manual-1.2.0.pdf) | Printable version of the manual (generated) |
| [Getting started](GETTING_STARTED.md) | Client library: install, configure, first API call |
| [Dashboard](DASHBOARD.md) | Pages, EV energy model, architecture choices, JSON API |
| [Dashboard architecture](DASHBOARD-ARCHITECTURE.md) | Components, data flow, schema, threading, caching |
| [Dashboard API](DASHBOARD-API.md) | All HTTP endpoints with request/response examples |
| [Configuration](CONFIGURATION.md) | Environment variables, add-on options, Settings precedence |
| [Docker](DOCKER.md) | Published image, compose, add-on, backup, upgrades |
| [Home Assistant](HOME_ASSISTANT.md) | MQTT discovery, entities, JSON dump, input topics, automations |
| [Troubleshooting](TROUBLESHOOTING.md) | Symptom → cause → fix, logs and diagnostics |
| [Development](DEVELOPMENT.md) | Build, tests, local run, manual PDF, container publishing |
| [Architecture (library)](ARCHITECTURE.md) | Client library design and authentication flow |
| [API reference (library)](API.md) | `IMyToyotaClient` methods and models |

## EV-first summary

- Fuel/ICE fields are intentionally absent from the dashboard, API, CSV and MQTT.
- Toyota exposes SOC/range/charging status but **no kWh counters**; the dashboard derives energy from
  the usable battery capacity.
- Charging loss is **measured** with a wallbox counter or manual reading, otherwise **estimated** and
  labelled as such.
- Known model profiles (bZ4X: 64 kWh usable, 18 kWh/100 km, 11/150 kW) supply defaults.
- The Energy page shows sessions, AC/DC loss, an energy budget, charging curves, monthly battery health
  and a live ETA to 80%/100%.

## Regenerating the manual

```powershell
python scripts/build-manual.py
# or
.\scripts\build-manual.ps1
```

Requirements: Python 3 with `markdown`, `pypdf`, `fpdf2`, and Chrome/Edge. The script writes
`docs/manual.html` and `docs/SharpToyotaDashboard-Manual-<version>.pdf`, including a table of contents
with page numbers and a footer on every page.

## Documentation conventions

- English for repository docs, Dutch for the end-user manual.
- Every configuration value in the manual/Configuration must also exist in code or compose/add-on.
- API examples use `VIN` and `SESSION_ID` placeholders.
- When behaviour changes, update the CHANGELOG, the relevant doc and the manual source in the same PR.
