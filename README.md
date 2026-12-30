<div align="center">
  <img src="assets/ToyoCL.png" alt="Sharp Toyota Client logo" width="120" height="120" />

# SharpToyotaClient

[![NuGet](https://img.shields.io/nuget/v/SharpToyotaClient.svg?color=blue)](https://www.nuget.org/packages/SharpToyotaClient/)
[![Container](https://img.shields.io/badge/ghcr.io-sharp--toyota--dashboard-blue?logo=docker)](https://github.com/MPCoreDeveloper/SharpToyotaClient/pkgs/container/sharp-toyota-dashboard)
[![License](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-11.0-blue.svg)](https://dotnet.microsoft.com/download)
[![C#](https://img.shields.io/badge/C%23-15.0-blue.svg)](https://docs.microsoft.com/en-us/dotnet/csharp/)
[![Quality Gate Status](https://sonarcloud.io/api/project_badges/measure?project=MPCoreDeveloper_Posseth.Toyota.Client&metric=alert_status)](https://sonarcloud.io/project/overview?id=MPCoreDeveloper_Posseth.Toyota.Client)
[![Sponsor](https://img.shields.io/badge/sponsor-GitHub-db61a2.svg?logo=github&logoColor=white)](https://github.com/sponsors/MPCoreDeveloper)

A modern .NET 11 / C# 15 client library for interacting with Toyota's MyToyota Connected Services API. This project provides a fluent, async-first interface to access comprehensive vehicle data including location, status, climate control, remote commands, and more.

The repository also ships **SharpToyotaDashboard**: a self-hosted Blazor dashboard (Docker + Home Assistant
app) that stores everything in an encrypted [SharpCoreDB](https://github.com/MPCoreDeveloper/SharpCoreDB)
file and hardens itself with [SafeWebCore](https://github.com/MPCoreDeveloper/SafeWebCore).

**Library (NuGet):**

```bash
dotnet add package SharpToyotaClient
```

The package is multi-targeted (`net10.0` + `net11.0`) and is published by
[`.github/workflows/publish-nuget.yml`](.github/workflows/publish-nuget.yml) with **NuGet Trusted
Publishing** (GitHub OIDC): no long-lived API key is stored anywhere, the workflow exchanges a
short-lived key right before the push.

[![Open your Home Assistant instance and show the add app repository dialog with a specific repository URL pre-filled.](https://my.home-assistant.io/badges/supervisor_add_addon_repository.svg)](https://my.home-assistant.io/redirect/supervisor_add_addon_repository/?repository_url=https%3A%2F%2Fgithub.com%2FMPCoreDeveloper%2FSharpToyotaClient)

**Handleidingen / manuals:** [Nederlands PDF](docs/SharpToyotaDashboard-Manual-1.8.0.pdf) ·
[English PDF](docs/SharpToyotaDashboard-Manual-EN-1.8.0.pdf) ·
[Markdown NL](docs/MANUAL.md) · [Markdown EN](docs/MANUAL-EN.md) ·
[documentatie-index](docs/README.md)

</div>

## UI client

The Blazor client is a responsive cockpit: a sticky desktop sidebar, mobile drawer, metric cards,
accessible focus states and localized controls. The screenshots below are captured from a live
vehicle in **English** and show the three built-in display modes. VIN and location links are redacted.

| Dark | Light | High contrast |
|:---:|:---:|:---:|
| [![Dark dashboard](docs/screenshots/dashboard-dark.png)](docs/screenshots/dashboard-dark.png) | [![Light dashboard](docs/screenshots/dashboard-light.png)](docs/screenshots/dashboard-light.png) | [![High-contrast dashboard](docs/screenshots/dashboard-contrast.png)](docs/screenshots/dashboard-contrast.png) |

The theme and language selectors in the top-right are available on every page. System, dark, light
and high-contrast themes are stored per browser; the UI falls back to the browser language and
supports English, Dutch, German, French and Spanish.

## 🚗 Dashboard (EV-first)

```bash
cp .env.example .env          # TOYOTA_USERNAME, TOYOTA_PASSWORD, SHARPCOREDB_PASSWORD
docker compose up -d --build  # → http://localhost:8080
```

Or pull the published multi-arch image (amd64 + arm64):

```bash
docker pull ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
```

- **EV-only by design** — state of charge, range, charging state, climate, lock state and location.
  Fuel/ICE data is intentionally not tracked or shown.
- **Energy accounting** (`/energy`) — kWh is derived from the state-of-charge drop and the usable
  battery capacity: consumption in kWh/100 km, charging sessions, **charging loss**, cost per session
  and per 100 km, an energy budget (driving / climate / standby / charging loss), efficiency by
  temperature and speed, and an estimated full-range battery-health trend.
- **Charging loss, measured or honest** — publish a wallbox kWh counter to
  `toyota/<vin>/input/charger_energy` or type a reading per session in the UI. Without a counter the
  loss is estimated with configurable AC/DC efficiency and explicitly labelled *estimated*.
- **Automatic outside temperature (optional)** — Toyota never reports the air temperature. Pick a
  provider in **Settings → Ambient temperature**: Open-Meteo (default) and MET Norway are free and
  worldwide, **KNMI** uses the Dutch 10-minute station network (free API key), Bright Sky (DWD) covers
  Germany, and OpenWeatherMap works with a free key. Keys are stored encrypted, per provider, and your
  own MQTT sensor still wins while it is fresh.
- **Toyota EV presets** — pick the exact car per VIN: bZ4X 2022–2024 with 1-phase 6.6 kW or 3-phase
  11 kW, the 2025+ 57.7/73.1 kWh batteries with 11 or 22 kW AC, the bZ4X Touring 74.7 kWh, and the
  C-HR+ 57.7/77 kWh (FWD/AWD). The 2022 Launch Edition preset carries the 20-inch/glass-roof
  calibration of **19.4 kWh/100 km**. Every session has a **charging curve** (power vs. SOC) so the DC
  taper is visible, and the Energy page splits AC and DC loss and peak power.
- **Trips** — route map over OpenStreetMap tiles, CSV export with `energy_kwh` and `kwh_per_100km`,
  recurring-route comparison, **similar trips** ranked by SharpCoreDB's vector engine
  (`GET /api/vehicles/{vin}/trips/{tripId}/similar`) and a service reminder from the odometer trend.
- **Responsive cockpit UI** — a sticky desktop sidebar and mobile off-canvas drawer, Bootstrap-style
  cards, grids, buttons and tables, plus **system/dark/light/high-contrast** themes with WCAG focus
  states and reduced-motion support.
- **Five UI languages** — English, Dutch, German, French and Spanish via portable gettext `.po`
  catalogs. The browser `Accept-Language` header is used by default; an explicit choice is stored in
  a cookie and wins on later visits.
- Credentials are entered in **Settings** and stored in the encrypted SharpCoreDB (master password from
  env, a generated `master.key`, or the unlock screen). The same page sets battery capacity, price and
  charging efficiency.
- **Home Assistant** — MQTT discovery for EV sensors (including kWh/100 km, charging loss, energy cost
  and estimated full range), the **outside temperature** from the weather provider or the input topic,
  a **full JSON state dump** on `toyota/<vin>/state`, and input topics for charger energy, ambient
  temperature and electricity price.
- **Route & range planner** — plan a trip and see whether this car makes it: the route with its
  elevation profile, the forecast temperature and wind along it, the vehicle's own measured
  consumption, and DC charging stops (with the charging time from its own measured curve) when the
  trip is longer than one charge. A **self-calibration** fits rolling resistance, drag area and heating
  power on your own trips (with historical weather backfilled) and labels those plans `calibrated`.
  Available as `POST /api/vehicles/{vin}/plan` and as the **Planner** page.
- Single container on .NET 11 with a non-root app process, `/data` volume, built-in health check and
  A+ security headers.
- Also installable as a Home Assistant app from this repository, with ingress, MQTT discovery and a
  `/healthz` watchdog. Add the repository under **Settings → Apps → Repositories**, install **Sharp
  Toyota Dashboard** and open it from the sidebar. See
  [`toyota_dashboard/DOCS.md`](toyota_dashboard/DOCS.md).

### 🧬 Built on SharpCoreDB (we eat our own dogfood)

The dashboard is the reference application for [SharpCoreDB](https://github.com/MPCoreDeveloper/SharpCoreDB):
everything it knows lives in **one encrypted `.scdb` file**, and the newest SharpCoreDB capability is
used the moment it is available.

| What we store | Why the engine matters |
|---|---|
| vehicles, snapshots, trips, energy sessions, ambient temperatures, trip weather, the fitted route model | one file, AES-256-GCM page encryption, ACID transactions and crash-atomic writes — a power cut during a sync does not corrupt the history |
| credentials and provider API keys | they never leave the encrypted file; the key is derived from the master password (env, add-on option, `master.key`, or the unlock screen) |
| **trip feature vectors** (`trip_vectors.embedding`) | SharpCoreDB's **vector engine**: a `VECTOR(13)` column with an **HNSW** index answers "which past trips look like this one?" with `ORDER BY vec_distance_cosine(…)` |

The vector story is deliberately **local and model-free**: the 13 dimensions are built from numbers the
car already reports (distance, duration, average and maximum speed, consumption, state-of-charge drop,
hour of day as sin/cos, weekday, start position, driving bearing as sin/cos). No OpenAI key, no
embedding service, no data leaving the house — and it still finds the motorway runs that resemble
today's trip better than a bucket average does.

```bash
# rebuild the vectors (and ensure the HNSW index) for one vehicle
curl -X POST http://localhost:8080/api/vehicles/{vin}/trips/vectors/refresh

# the five trips that most resemble a given trip
curl http://localhost:8080/api/vehicles/{vin}/trips/{tripId}/similar?limit=5
```

We publish what we find: two SharpCoreDB issues surfaced by this integration are documented in
[`docs/SHARPCOREDB.md`](docs/SHARPCOREDB.md) and reported upstream
([#1056](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1056)) — an index built on an empty
table guessed 1536 dimensions, and a distance function in a `SELECT` list returned every column instead
of the value. Both are fixed in SharpCoreDB **2.3.22**, which this project now runs: the HNSW index is
declared in the schema and the similarity score comes directly from SQL's `vec_distance_cosine`.

### Toyota EV profiles (16 presets)

Pick the exact car per VIN in **Settings → EV energy**. `Automatic` matches the model name the
Toyota API returns; every other preset is chosen manually. Usable capacity drives every kWh, loss
and cost calculation and stays editable for a calibrated value.

| Preset key | Car | Usable | Gross | kWh/100 km | AC | DC |
|---|---|---:|---:|---:|---|---:|
| `bz4x` *(auto)* | bZ4X 2022–2024 | 64.0 | 71.4 | 18.3 | 11 kW · 3-phase | 150 kW |
| `bz4x-touring` *(auto)* | bZ4X Touring 2026 | 71.0 | 74.7 | 17.8 | 11 kW · 3-phase | 150 kW |
| `chrplus` *(auto)* | C-HR+ 2026 | 54.0 | 57.7 | 16.6 | 11 kW · 3-phase | 150 kW |
| `bz4x-2022-1phase` | bZ4X 2022–2024 · early cars | 64.0 | 71.4 | 18.3 | 6.6 kW · 1-phase | 150 kW |
| `bz4x-2022-launch-edition` | bZ4X 2022 Launch Edition · 20" · glass roof | 64.0 | 71.4 | **19.4** | 6.6 kW · 1-phase | 150 kW |
| `bz4x-2022-launch-edition-3phase` | same trim, 3-phase charger | 64.0 | 71.4 | **19.4** | 11 kW · 3-phase | 150 kW |
| `bz4x-2022-awd` | bZ4X 2022–2024 AWD | 64.0 | 71.4 | 18.6 | 11 kW · 3-phase | 150 kW |
| `bz4x-2025-577` | bZ4X 2025+ · 57.7 kWh | 54.0 | 57.7 | 17.7 | 11 kW · 3-phase | 150 kW |
| `bz4x-2025-731-11` | bZ4X 2025+ · 73.1 kWh | 69.0 | 73.1 | 17.9 | 11 kW · 3-phase | 150 kW |
| `bz4x-2025-731-22` | bZ4X 2025+ · 73.1 kWh · high grade | 69.0 | 73.1 | 17.9 | 22 kW · 3-phase | 150 kW |
| `bz4x-2025-awd-22` | bZ4X 2025+ AWD · 73.1 kWh | 69.0 | 73.1 | 18.4 | 22 kW · 3-phase | 150 kW |
| `bz4x-touring-awd-22` | bZ4X Touring 2026 AWD | 71.0 | 74.7 | 18.4 | 22 kW · 3-phase | 150 kW |
| `chrplus-577` | C-HR+ · 57.7 kWh | 54.0 | 57.7 | 16.6 | 11 kW · 3-phase | 150 kW |
| `chrplus-77-11` | C-HR+ · 77 kWh | 72.0 | 77.0 | 16.7 | 11 kW · 3-phase | 150 kW |
| `chrplus-77-22` | C-HR+ · 77 kWh · high grade | 72.0 | 77.0 | 16.7 | 22 kW · 3-phase | 150 kW |
| `chrplus-77-awd-22` | C-HR+ AWD · 77 kWh | 72.0 | 77.0 | 18.7 | 22 kW · 3-phase | 150 kW |

Two things people ask about:

- **There is no 64 kWh *gross* bZ4X.** 64 kWh is the usable part of the 71.4 kWh pack; a 64 kWh
  gross preset would make every kWh, loss and cost figure wrong.
- **Toyota does not offer a 2-phase charger.** It is 6.6 kW single-phase or 11/22 kW three-phase.
  Using two phases of a three-phase supply is a wallbox decision, not a car profile.

Docs: [Dashboard](docs/DASHBOARD.md) · [Dashboard API](docs/DASHBOARD-API.md) ·
[Architecture](docs/DASHBOARD-ARCHITECTURE.md) · [Configuration](docs/CONFIGURATION.md) ·
[Docker](docs/DOCKER.md) · [Home Assistant](docs/HOME_ASSISTANT.md) ·
[Troubleshooting](docs/TROUBLESHOOTING.md) · [Manual PDF (NL)](docs/SharpToyotaDashboard-Manual-1.8.0.pdf) ·
[Manual PDF (EN)](docs/SharpToyotaDashboard-Manual-EN-1.8.0.pdf) ·
[Spec & plan](specs/001-toyota-dashboard/spec.md)

## 📋 Table of Contents

- [Dashboard](#-dashboard-ev-first-new-in-20)
- [Manual (PDF, NL)](docs/SharpToyotaDashboard-Manual-1.8.0.pdf)
- [Manual (PDF, EN)](docs/SharpToyotaDashboard-Manual-EN-1.8.0.pdf)
- [Features](#-features)
- [Installation](#-installation)
- [Quick Start](#-quick-start)
- [Dependency Injection](#-dependency-injection)
- [Documentation](#-documentation)
- [Container image](#container-image)
- [Contributing](#-contributing)
- [License](#-license)
- [Disclaimer](#-disclaimer)

## ✨ Features

- **Async-First**: All operations are fully asynchronous with cancellation token support
- **Fluent Configuration**: Easy, chainable builder pattern for client setup
- **Dependency Injection**: First-class `IServiceCollection` integration via `AddToyotaClient()`
- **Type-Safe**: Strong typing for all API contracts and responses
- **Comprehensive API**: Access to vehicles, location, climate control, remote commands, trip history, and more
- **Token Caching**: Automatic token caching to minimize login overhead
- **Error Handling**: Precise exceptions for different failure scenarios
- **Performance**: Built with .NET 11 and C# 15 for optimal performance

## 📦 Installation

Install the NuGet package:

```bash
dotnet add package SharpToyotaClient
```

Or via Package Manager:

```
Install-Package SharpToyotaClient
```

## 🚀 Quick Start

> **Security note:** The client works out of the box with Toyota's **public** OneApp client
> identifier (`Constants.PUBLIC_API_KEY`). It is not a credential — it ships with the official
> Toyota app and is present in all public open-source Toyota clients; the SonarCloud S6418
> finding is explicitly suppressed with justification in the source. If Toyota ever rotates the
> key, override it via the `TOYOTA_API_KEY` environment variable or the `ToyotaApi:ApiKey`
> configuration section:
>
> ```bash
> export TOYOTA_API_KEY=your-api-key
> # PowerShell: $env:TOYOTA_API_KEY = "your-api-key"
> ```

```csharp
using SharpToyotaClient;

// Create and configure the client
var client = new MyToyotaClient()
    .UseCredentials("your-username", "your-password")
    .UseTimeout(30)
    .UseTokenCaching(true);

// Authenticate
var loginSuccess = await client.LoginAsync();
if (!loginSuccess)
    throw new InvalidOperationException("Login failed");

// Get your vehicles
var vehicles = await client.GetVehiclesAsync();
foreach (var vehicle in vehicles?.Data ?? [])
{
    Console.WriteLine($"VIN: {vehicle.Vin}, Name: {vehicle.Nickname}");
}

// Get vehicle status
var location = await client.GetLocationAsync("JTHJP5C27D5012345");
Console.WriteLine($"Location: {location?.Data?.Latitude}, {location?.Data?.Longitude}");

// Control your vehicle
var result = await client.StartClimateControlAsync("JTHJP5C27D5012345");
if (result?.IsSuccess == true)
    Console.WriteLine("Climate control started");
```

## 💉 Dependency Injection

`SharpToyotaClient` ships with built-in support for the [.NET Options pattern](https://learn.microsoft.com/dotnet/core/extensions/options) and `Microsoft.Extensions.DependencyInjection`.

### Option A — Inline lambda (recommended for simple setups)

```csharp
// Program.cs
using SharpToyotaClient.Extensions;

builder.Services.AddToyotaClient(options =>
{
    options.Username       = builder.Configuration["Toyota:Username"]!;
    options.Password       = builder.Configuration["Toyota:Password"]!;
    options.TimeoutSeconds = 30;
    options.Logger         = msg => Console.WriteLine(msg); // optional
});
```

### Option B — Bind from `appsettings.json`

Add a section to your `appsettings.json`:

```json
{
  "ToyotaClient": {
    "Username": "your@email.com",
    "Password": "your-password",
    "TimeoutSeconds": 30,
    "UseTokenCaching": true
  },
  "ToyotaApi": {
    "ApiKey": "your-api-key"
  }
}
```

Then register:

```csharp
// Program.cs
using SharpToyotaClient;
using SharpToyotaClient.Extensions;

builder.Services.AddToyotaClient(
    builder.Configuration.GetSection(ToyotaClientOptions.SectionName));
```

### Consuming `IMyToyotaClient`

Once registered, inject `IMyToyotaClient` anywhere in your application:

```csharp
public class VehicleService(IMyToyotaClient client)
{
    public async Task<string?> GetFirstVinAsync(CancellationToken ct = default)
    {
        await client.LoginAsync(ct);
        var vehicles = await client.GetVehiclesAsync(ct);
        return vehicles?.Data?.FirstOrDefault()?.Vin;
    }
}
```

> **Security tip:** Never store credentials in `appsettings.json` for production.  
> Use [Secret Manager](https://learn.microsoft.com/aspnet/core/security/app-secrets) in development  
> and [Azure Key Vault](https://learn.microsoft.com/azure/key-vault/general/overview) or environment variables in production.

For a full walkthrough see **[docs/GETTING_STARTED.md](docs/GETTING_STARTED.md)**.

## 📚 Documentation

| Document | Contents |
|----------|----------|
| [Documentation index](docs/README.md) | Start page for every doc |
| [Manual (Dutch)](docs/MANUAL.md) · [PDF](docs/SharpToyotaDashboard-Manual-1.8.0.pdf) | Installatie- en gebruikershandleiding |
| [Manual (English)](docs/MANUAL-EN.md) · [PDF](docs/SharpToyotaDashboard-Manual-EN-1.8.0.pdf) | Installation and user guide |
| [Dashboard](docs/DASHBOARD.md) | Pages, EV model, calculations, JSON API |
| [Dashboard architecture](docs/DASHBOARD-ARCHITECTURE.md) | Components, data flow, schema, MQTT design |
| [Dashboard API](docs/DASHBOARD-API.md) | HTTP endpoints and examples |
| [Configuration](docs/CONFIGURATION.md) | Environment, add-on and Settings reference |
| [Docker](docs/DOCKER.md) | Image, compose, backup, upgrades |
| [Home Assistant](docs/HOME_ASSISTANT.md) | Discovery, entities, JSON dump, inputs |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | Symptom → cause → fix |
| [Development](docs/DEVELOPMENT.md) | Build, tests, manual PDF, container publish |
| [Getting Started](docs/GETTING_STARTED.md) | Client library quick start |
| [API Reference](docs/API.md) | `IMyToyotaClient` reference |
| [Architecture (library)](docs/ARCHITECTURE.md) | Client library design |

## 📁 Project Structure

```
SharpToyotaClient/
|-- src/
|   |-- SharpToyotaClient/              # Client library (net11.0 / C# 15)
|   |   |-- Extensions/                 # DI extension methods
|   |   |-- Interfaces/                 # Public API contracts
|   |   |-- Models/                     # API response/request models
|   |   |-- Services/                   # Core business logic
|   |   `-- ToyotaClientOptions.cs      # DI / Options-pattern configuration
|   |-- SharpToyotaClient.Dashboard/    # Blazor dashboard (Blazor + SharpCoreDB + SafeWebCore)
|   `-- SharpToyotaClient.Demo.Console.App/  # Example usage
|-- tests/
|   |-- SharpToyotaClient.Tests/        # Library unit + (skippable) integration tests
|   `-- SharpToyotaClient.Dashboard.Tests/   # Offline dashboard tests
|-- assets/                             # Project logo
`-- docs/                               # Documentation
```

## Container image

Published on GitHub Container Registry, public and multi-arch:

```bash
docker pull ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
```

| Tag | Meaning |
|-----|---------|
| `latest` | newest build from `master` |
| `1.7.0` | version from the dashboard csproj |
| `sha-<commit>` | immutable build of one commit |

- Platforms: `linux/amd64`, `linux/arm64` (Raspberry Pi 4/5, NAS, mini-PC)
- Index digest: `sha256:c7d855b99cd82ad1fccaac2968d2f5bc6b6e76805fb0bdaa3910a097dab9e458`
- Built and pushed by `.github/workflows/container.yml` (Buildx + QEMU, GHCR, public package)
- Runs as non-root `app` by default (the Home Assistant image briefly fixes `/data` ownership and
  drops to `app`), listens on `8080`, persists only `/data`, built-in health check


## 🛠️ Requirements

- **.NET 10 or later** for the client library (multi-targeted: `net10.0` + `net11.0`)
- **.NET 11** for the dashboard app (it always picks the `net11.0` asset)
- **C# 15** (or later) when you build from source
- **Toyota Connected Services Account**

## 🧪 Testing

To run the test suite:

```bash
# Unit tests
dotnet test

# With coverage (requires dotnet-coverage)
dotnet-coverage collect -f cobertura -o coverage.cobertura.xml dotnet test
```

### Environment Variables for Tests

Integration tests require valid Toyota credentials:

```bash
export TOYOTA_USERNAME=your-username
export TOYOTA_PASSWORD=your-password
export TOYOTA_API_KEY=your-api-key
dotnet test
```

## 🎯 Supported Features

### Vehicle Information
- Get all associated vehicles

### Electric/EV Status
- Battery level and charging status
- Real-time EV status data
- Charging commands (charge now / scheduled charging)

### Climate Control
- Get climate settings and status
- Start/stop climate control (incl. full v2 settings presets)
- Refresh climate status

### Remote Commands
- Lock/unlock vehicle
- Start/stop engine
- Control lights
- Open trunk
- Hazard lights

### Vehicle Telemetry
- Current location
- Lock status (doors, trunk, windows)
- Health diagnostics
- Telemetry data
- Service history

### Battery & Location Monitor
- `MonitorDrivingTelemetryAsync()` — polls battery SOC/range + geo location with an adaptive cadence:
  - **Driving** (odometer changes): every 30s, optional wake
  - **Charging**: every 2 min, no wake
  - **Parked**: every 10 min, reads cached data **without ever waking the vehicle** → no 12V-battery drain when the car isn't on a charger

### Trip Management
- Trip history with optional route data
- Trip summaries
- Trip statistics

### Notifications
- Recent vehicle notifications

## 🔒 Security

- **Never hardcode credentials** - Use environment variables or configuration files
- **Token caching** is enabled by default but can be disabled if needed
- **Secure storage** - Consider using Azure Key Vault or similar for sensitive data in production
- See [SECURITY.md](SECURITY.md) for more details

## 🤝 Contributing

We welcome contributions! Please see [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines.

## 📜 License

This project is licensed under the **MIT License** - see the [LICENSE](LICENSE) file for details.

Copyright © 2026 MPCoreDeveloper

### Attribution

This project is based on [Abraham.MyToyotaClient](https://github.com/abraham/MyToyotaClient), which is licensed under the Apache License 2.0. We acknowledge and thank the original author for their work.

## ⚠ Disclaimer

**This is an unofficial client library and is not affiliated with, endorsed by, or associated with Toyota Motor Corporation or any of its subsidiaries.**

Use at your own risk. The authors assume no responsibility for any misuse, damage, or issues arising from the use of this library. Ensure you comply with Toyota's Terms of Service and respect their API usage policies.

## 📞 Support

- 🐛 [Report Issues](https://github.com/MPCoreDeveloper/SharpToyotaClient/issues)
- 💡 [Request Features](https://github.com/MPCoreDeveloper/SharpToyotaClient/issues)
- 📖 [View Documentation](docs/)
- 📧 [Check Discussions](https://github.com/MPCoreDeveloper/SharpToyotaClient/discussions)
- 📊 [SonarCloud quality gate](https://sonarcloud.io/project/overview?id=MPCoreDeveloper_Posseth.Toyota.Client)

### ❤️ Donate

SharpToyotaClient, the dashboard, the manuals and the Home Assistant app are built in spare time.
If this project saves you hours, a one-off or monthly sponsorship keeps it maintained:

[![Sponsor on GitHub](https://img.shields.io/badge/%E2%9D%A4%EF%B8%8F_Sponsor-MPCoreDeveloper-db61a2.svg?logo=github&logoColor=white)](https://github.com/sponsors/MPCoreDeveloper)

Prefer another channel? [Open an issue](https://github.com/MPCoreDeveloper/SharpToyotaClient/issues)
or use the contact form on [posseth.com](https://www.posseth.com) — a direct link is added here as soon
as one exists.
