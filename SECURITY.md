# Security Policy

## Supported Versions

| Version | Supported          |
| ------- | ------------------ |
| latest  | :white_check_mark: |

## Reporting a Vulnerability

If you discover a security vulnerability in this project, please report it responsibly.

**Do NOT open a public GitHub issue for security vulnerabilities.**

Instead, please report it via **GitHub's private vulnerability reporting** at https://github.com/MPCoreDeveloper/SharpToyotaClient/security/advisories/new with:

- A description of the vulnerability
- Steps to reproduce the issue
- Any potential impact
- Suggested fix (if you have one)

### What to Expect

- **Acknowledgment** within 48 hours of your report
- **Assessment** of the vulnerability within 1 week
- **Fix and disclosure** coordinated with you

## Security Considerations

This library handles authentication tokens for the Toyota Connected Services API. Contributors and users should be aware of:

- **Never commit credentials** — Use environment variables or secure file storage
- **Token caching** — Cached tokens contain access and refresh tokens. The default cache file (`toyota_credentials_cache_contains_secrets.json`) should be added to `.gitignore`
- **SSL validation** — The client has an option to bypass SSL validation for development. Never use this in production
- **API keys** — The client ships with a built-in **public** OneApp client identifier (`Constants.PUBLIC_API_KEY`). It is a publicly distributed key used by the Toyota OneApp mobile application and is not a credential; the SonarCloud S6418 finding is explicitly suppressed with justification in the source. To rotate or override it, set the `ToyotaApi:ApiKey` configuration section or the `TOYOTA_API_KEY` environment variable

## Best Practices for Users

1. Store credentials in environment variables, not in code
2. Add token cache files to `.gitignore`
3. Use short-lived tokens when possible
4. Do not log full access tokens in production
5. Keep the library updated to the latest version

## Dashboard security model

The self-hosted dashboard (`src/SharpToyotaClient.Dashboard`) adds:

- **Encrypted storage** — SharpCoreDB AES-256-GCM; the master password comes from
  `SHARPCOREDB_PASSWORD`, the add-on option, a generated `master.key`, or the unlock screen. The app never
  silently runs unencrypted.
- **Layered secrets** — Toyota and MQTT passwords get an extra AES-256-GCM layer (PBKDF2-SHA256,
  210,000 iterations, per-install salt) on top of the database encryption. They are never logged, never
  rendered back and never returned by the JSON API.
- **Locked mode** — without a key the API answers `423`; only `/unlock`, `/login`, `/healthz`, `/auth/*`
  and static assets are reachable.
- **Web hardening** — SafeWebCore Blazor/WebSocket preset: nonce-based CSP, HSTS, frame-ancestors and A+
  headers. No third-party assets except optional OpenStreetMap tiles (`MAP_TILES=false` removes them).
- **Optional login** — `DASHBOARD_PASSWORD` enables a cookie login for UI and API; unset means "trusted
  network only" and the UI says so.
- **Opt-in remote control** — lock/unlock/climate/charge commands require `ENABLE_REMOTE_COMMANDS=true`
  and a UI confirmation; every run is audited in `sync_runs`.
- **MQTT inputs** — `input/*` payloads are numeric only and invalid values are ignored/logged. The JSON
  dump contains location and energy; use a trusted broker.
- **No hidden telemetry** — the only outbound traffic is Toyota, your MQTT broker and (optionally) OSM
  tiles.

If you expose the dashboard publicly, put it behind TLS and enable `DASHBOARD_PASSWORD`. Do not publish
the MQTT JSON dump to a public broker.

