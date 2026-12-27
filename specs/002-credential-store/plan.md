# Implementation Plan: Encrypted credential store & master key

**Branch**: `002-credential-store` | **Date**: 2026-12-27 | **Spec**: [spec.md](./spec.md)

## Summary

Move the master-password decision into a dedicated resolver and persist Toyota/MQTT credentials inside
the encrypted SharpCoreDB, protected a second time with AES-GCM so a copied row is still useless.
Add an unlock flow for the "database exists but key is missing" case, an auto-generated `0600` key file
for zero-config installs, and Settings forms that take effect without a restart.

## Technical Context

**Language/Version**: C# 15 / .NET 11 (unchanged)
**Storage**: SharpCoreDB `.scdb` + new `app_secrets` table; `<data>/master.key` (0600) for generated keys
**Crypto**: PBKDF2-SHA256 (210 000 iterations, 16-byte salt in `app_settings`) → AES-256-GCM (12-byte
nonce, 16-byte tag), payload `v1|nonce|tag|ciphertext` base64
**Testing**: xUnit v3, temp SharpCoreDB per test, no network

## Design

```
MasterKeyResolver ──→ (password, origin) ──→ DashboardDatabase
   env → addon → master.key → generate            │
                                                  ▼
CredentialStore ──→ SecretProtector ──→ SecretRepository ──→ app_secrets
   ▲                      (key derived from master password)
   │ precedence: DB → env → addon → TOYOTA_CREDENTIALS_DIR (dev)
   ├── ToyotaSession (rebuilds the client when credentials change)
   └── MqttSettingsProvider (rebuilds the MQTT connection when settings change)
```

- `DashboardDatabase` opens eagerly when a password is resolvable; otherwise it starts in **locked**
  mode (`IsLocked = true`) and `UnlockAsync(password)` opens it. A middleware redirects to `/unlock`.
- `DashboardDatabase` keeps the master password in memory and exposes `ProtectSecret`/`UnprotectSecret`.
- `CredentialStore` caches the effective Toyota credentials and raises `Changed`; `ToyotaSession`
  compares a fingerprint and rebuilds `MyToyotaClient` when needed.
- `MqttSettingsProvider` merges DB settings over configuration; `MqttConnection` reconnects when the
  fingerprint changes and `HomeAssistantPublisher` no longer exits when MQTT is disabled at startup.
- `SyncCoordinator` short-circuits with a clear message while the database is locked.

## Constitution Check

| Gate | Status | Notes |
|------|--------|-------|
| Reuse MPCoreDeveloper modules | PASS | SharpCoreDB remains the only store; SafeWebCore headers untouched |
| Security by default | PASS | Encryption at rest + field-level AES-GCM, 0600 key file, write-only secrets, no plaintext logs |
| Testable without network | PASS | Crypto, resolver, precedence and repositories tested offline |
| No breaking changes | PASS | Environment-based deployments keep working (env wins over generated key file, UI over env) |

## Files

```text
src/SharpToyotaClient.Dashboard/
├── Data/SecretProtector.cs          # PBKDF2 + AES-GCM (pure, tested)
├── Data/SecretRepository.cs         # app_secrets table
├── Data/MasterKeyResolver.cs        # env → addon → key file → generate → missing
├── Data/DashboardDatabase.cs        # lazy open, unlock, protect/unprotect, key origin
├── Services/CredentialStore.cs      # precedence, cache, change notification, dev folder
├── Services/HomeAssistant/MqttSettingsProvider.cs
├── Components/Pages/Unlock.razor    # master password prompt
├── Components/Pages/Settings.razor  # credential + MQTT forms
└── Program.cs                       # DI, lock middleware, /auth/unlock
tests/SharpToyotaClient.Dashboard.Tests/
├── SecretProtectorTests.cs
├── CredentialStoreTests.cs
└── MasterKeyTests.cs
```

## Task Overview

See [tasks.md](./tasks.md): crypto → schema → key resolver → database unlock → credential store →
session/MQTT wiring → UI → tests → docs → validation.
