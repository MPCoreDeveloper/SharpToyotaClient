# Development

## Prerequisites

- .NET SDK **11.0.101** (pinned in `global.json`), C# 15
- Docker (for container tests)
- Python 3 with `markdown`, `pypdf`, `fpdf2` (manual PDF)
- Chrome or Edge (manual PDF)
- Optional: Toyota credentials for integration tests

Node is not required for the dashboard UI.

## Build

```bash
dotnet build SharpToyotaClient.slnx
```

Projects:

| Project | Purpose |
|---------|---------|
| `src/SharpToyotaClient` | Toyota client library (NuGet) |
| `src/SharpToyotaClient.Dashboard` | Blazor + SharpCoreDB + MQTT dashboard |
| `src/SharpToyotaClient.Demo.Console.App` | Client usage example |
| `tests/SharpToyotaClient.Tests` | Library tests (offline + optional integration) |
| `tests/SharpToyotaClient.Dashboard.Tests` | Offline dashboard tests |

## Tests

```bash
dotnet test tests/SharpToyotaClient.Dashboard.Tests
dotnet test tests/SharpToyotaClient.Tests --filter "FullyQualifiedName~OfflineUnitTests"
```

The dashboard suite covers the EV engine, repositories against a real temporary SharpCoreDB, MQTT
payload generation, security/master-key behaviour and server-side page rendering. Tests must run offline.

Integration tests need:

```bash
export TOYOTA_USERNAME=...
export TOYOTA_PASSWORD=...
```

Do not run them in CI or against a production account unnecessarily.

## Run locally

```powershell
.\scripts\run-dashboard-dev.ps1
```

Manual equivalent:

```powershell
$env:SHARPCOREDB_PASSWORD = "local-dev-password-please-change"
$env:DASHBOARD_DATA_DIR   = "$env:TEMP\toyota-dash-data"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/SharpToyotaClient.Dashboard
```

Without Toyota credentials the app still starts; `/healthz` reports `degraded` and sync runs are recorded
as failed. Development can read credentials from `TOYOTA_CREDENTIALS_DIR`
(`ToyotaClientUsername.txt`, `ToyotaClientPassword.txt`); that path is ignored in Production.

## Dashboard structure

```text
Components/Pages/        Home, Energy, Trips, Statistics, Settings, Login, Unlock
Data/                    records, schema, repositories, EV parameters/profile
Services/                sync coordinator, EV engine, analytics, HA publisher
Endpoints/               JSON API + health
Security/                optional cookie auth
wwwroot/                 CSS, favicon
```

Key rules:

- Pure calculations live in `Services/EvEnergy.cs`, with no DB/network access.
- Derived data (sessions, trip energy, meter/ambient readings) must be reconstructable.
- Every query is bounded per vehicle with a `LIMIT`; see [DASHBOARD-ARCHITECTURE.md](DASHBOARD-ARCHITECTURE.md).
- New tables go into `DashboardSchema.Statements` and the warmup list.
- New pages get a render test; new MQTT payloads get payload tests.

## Manual PDF

The Dutch manual source is [MANUAL.md](MANUAL.md), the English source is
[MANUAL-EN.md](MANUAL-EN.md); the print stylesheet is [manual.css](manual.css).

```powershell
python scripts/build-manual.py              # Dutch
python scripts/build-manual.py --language en # English
# or
.\scripts\build-manual.ps1
```

The script:

1. reads the dashboard version from the csproj;
2. converts Markdown to HTML (Python-Markdown);
3. prints with headless Chrome/Edge (A4, no browser header/footer);
4. collects heading page numbers and rebuilds the TOC with page numbers;
5. stamps a footer (`SharpToyotaDashboard | … | vX.Y.Z` and `Pagina X van Y` for Dutch,
   `Page X of Y` for English) with fpdf2 + pypdf;
6. writes `docs/manual.html` / `docs/manual-en.html` and
   `docs/SharpToyotaDashboard-Manual-<version>.pdf` /
   `docs/SharpToyotaDashboard-Manual-EN-<version>.pdf`.

Useful flags:

```bash
python scripts/build-manual.py --output docs/preview.pdf --no-stamp
python scripts/build-manual.py --language en --output docs/preview-en.pdf --no-stamp
python scripts/build-manual.py --browser "C:\Program Files\Google\Chrome\Application\chrome.exe"
```

If Chrome is running with a locked profile, the script uses a temporary profile; if it still fails,
close Chrome or pass `EDGE_PATH`/`CHROME_PATH`.

## Container

Build locally:

```bash
docker build -t ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:dev .
docker run --rm -p 8080:8080 -e SHARPCOREDB_PASSWORD=test \
  ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:dev
```

The published image is built by `.github/workflows/container.yml` on every push to `master` that touches
the dashboard sources. It builds `linux/amd64` + `linux/arm64`, pushes `latest`, the csproj version and
`sha-<commit>` to GHCR, and makes the package public.

## Conventions

- Async all the way; `CancellationToken` on I/O.
- Nullable reference types enabled.
- XML documentation on public types/methods.
- Match the existing `record`/repository/primary-constructor style.
- No secrets, tokens or personal data in logs, tests or commits.
- Update CHANGELOG, relevant docs and `docs/MANUAL.md` when behaviour changes.

## Releases

1. Update `<Version>` in `src/SharpToyotaClient.Dashboard/SharpToyotaClient.Dashboard.csproj`.
2. Update `toyota_dashboard/config.yaml` version.
3. Update CHANGELOG + docs + manual and regenerate the PDF.
4. Commit, tag if desired, push to `master`; the workflow publishes the image.
