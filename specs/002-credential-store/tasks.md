# Tasks — 002-credential-store

Legend: `[ ]` todo, `[X]` done.

## Phase A — Crypto & storage

- [X] **T001** `SecretProtector`: PBKDF2-SHA256 (210k, 16-byte salt) + AES-256-GCM, versioned payload,
      tamper detection.
- [X] **T002** `app_secrets` table in `DashboardSchema` + `SecretRepository`.
- [X] **T003** `MasterKeyResolver`: env → add-on → `master.key` → generate (0600) → missing.
- [X] **T004** `DashboardDatabase`: eager open when resolvable, locked mode otherwise, `UnlockAsync`,
      `ProtectSecret`/`UnprotectSecret`, key origin/path exposed.

## Phase B — Credential plumbing

- [X] **T005** `CredentialStore` with precedence DB → env → add-on → `TOYOTA_CREDENTIALS_DIR` (dev only),
      cache + `Changed` event, save/clear.
- [X] **T006** `ToyotaSession` reads credentials per call, rebuilds the client on change.
- [X] **T007** `MqttSettingsProvider` (DB over configuration) and dynamic `MqttConnection` reconnect.
- [X] **T008** `HomeAssistantPublisher` keeps running when MQTT is disabled and picks up UI settings.
- [X] **T009** `SyncCoordinator` reports "database locked" instead of failing.

## Phase C — UI & endpoints

- [X] **T010** `/unlock` page + `POST /auth/unlock` (optional remember to key file).
- [X] **T011** Lock middleware (redirect everything except static assets, `/healthz`, `/unlock`, `/auth/*`).
- [X] **T012** Settings: Toyota credentials form (save/clear, masked, effective source) and MQTT form.
- [X] **T013** Home/health: locked + credential status surfaced; `/healthz` reports `locked`.
- [X] **T014** Fix: password fields never echoed; API responses unchanged.

## Phase D — Tests & docs

- [X] **T015** Tests: protector roundtrip/tamper/wrong key, resolver (env/keyfile/generate/locked),
      credential precedence + dev folder, secret repository.
- [X] **T016** Docs: DASHBOARD/DOCKER/quickstart (master key, UI credentials, dev folder), README/CHANGELOG.
- [X] **T017** Validate: build, full test suite, browser unlock/credential flow, docker rebuild + smoke test.
