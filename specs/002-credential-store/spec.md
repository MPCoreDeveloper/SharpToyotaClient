# Feature Specification: Encrypted credential store & master key

**Feature Branch**: `002-credential-store`

**Created**: 2026-12-27

**Status**: Implemented

**Input**: User description: "The development credentials live in C:\Credentials. In the real app the
credentials must be enterable in the UI and stored (in the encrypted SharpCoreDB). The master password
of the app must be stored safely somewhere, or — when it is missing — be entered and then stored safely."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Enter Toyota credentials in the UI (Priority: P1)

An operator installs the dashboard, opens Settings, types the MyToyota e-mail and password, saves, and
the next sync uses them — no restart, no environment variables, no config file editing.

**Why this priority**: Today credentials can only come from the environment; that blocks Home Assistant
add-on users and anyone who does not want secrets in a compose file.

**Independent Test**: Start with an empty database and no credential environment variables, save
credentials in Settings, press Refresh and see a successful sync (or a clear Toyota error).

**Acceptance Scenarios**:

1. **Given** no credentials configured, **When** the operator saves a username/password in Settings,
   **Then** the values are stored in the encrypted database only and the UI never shows the password again.
2. **Given** credentials were saved in the UI, **When** the container restarts, **Then** the dashboard
   still has them and the sync picks them up automatically.
3. **Given** credentials exist in the environment *and* in the UI, **When** a sync runs, **Then** the
   UI-stored values win and the Settings page says so.
4. **Given** the operator clears the credentials, **When** the next cycle runs, **Then** the dashboard
   reports "credentials not configured" and keeps the stored history intact.

---

### User Story 2 - Master password: safe default, explicit input (Priority: P1)

The database is encrypted with a master password. An operator either supplies it (env/add-on), or the
app generates a random one and stores it in a `0600` key file in the data volume, or — when a database
already exists but no key is available — the app asks for it on an unlock screen and can remember it.

**Why this priority**: Without a defined key story the credential store cannot be opened at all, and
silently writing plaintext would break the security promise of the whole feature.

**Independent Test**: (a) fresh `/data` without env → app starts, key file created with restrictive
permissions, status shown in Settings; (b) existing `.scdb` without key → app shows `/unlock`, wrong
password is rejected, correct password opens the dashboard; "remember" writes the key file.

**Acceptance Scenarios**:

1. **Given** `SHARPCOREDB_PASSWORD` is set, **When** the app starts, **Then** it uses that password and
   never creates a key file.
2. **Given** no password anywhere and no database file, **When** the app starts, **Then** it generates a
   32-byte random master password, stores it in `<data>/master.key` with owner-only permissions and logs a
   warning that an environment password is stronger.
3. **Given** a database exists and no password is available, **When** any page is opened, **Then** the app
   redirects to `/unlock`, and a correct password opens the dashboard (optionally persisting the key).
4. **Given** a wrong master password is entered, **When** unlocking, **Then** the app shows an error and
   does not create, truncate or overwrite the database.
5. **Given** the app is locked, **When** `/healthz` is requested, **Then** it answers (anonymous) with
   `status=locked` instead of failing the container health check.

---

### User Story 3 - MQTT settings from the UI (Priority: P2)

The operator configures broker host, port, username, password and discovery prefix in Settings; the
publisher connects (or reconnects) without a restart and Home Assistant discovers the entities.

**Why this priority**: The add-on path already configures MQTT, but a UI toggle makes the Docker and
development flows self-service.

**Independent Test**: Start without MQTT, save broker settings in Settings, watch the log show
`MQTT connected` and the discovery topics appear (`mosquitto_sub -t 'homeassistant/#'`).

**Acceptance Scenarios**:

1. **Given** no MQTT configuration, **When** the operator saves host/credentials, **Then** the publisher
   connects within one idle tick and publishes discovery + state.
2. **Given** a connected publisher, **When** the host or credentials change, **Then** the existing
   connection is dropped and a new one is used, without a container restart.
3. **Given** MQTT is configured in both environment and UI, **When** connecting, **Then** the UI values win.

### Edge Cases

- Master password contains Unicode or whitespace: stored verbatim, never trimmed, never logged.
- Key file is unreadable/corrupt: treated as "missing" → unlock screen, existing database untouched.
- Database password changed via env after a key file was used: the open fails; the message explains both
  sources instead of dumping a SharpCoreDB stack trace.
- Credentials saved while a sync is running: the running cycle finishes with the old client, the next
  cycle uses the new credentials.
- Passwords are write-only: responses, logs and the Settings page never echo them.
- Development credentials directory (`C:\Credentials`, `ToyotaClientUsername.txt` /
  `ToyotaClientPassword.txt`) is only read when `TOYOTA_CREDENTIALS_DIR` is set and never in Production.

## Requirements *(mandatory)*

- **FR-001**: The app MUST store Toyota username/password and the MQTT password in the encrypted
  SharpCoreDB (`app_secrets`), with password values additionally AES-256-GCM protected using a key
  derived (PBKDF2-SHA256, ≥200 000 iterations, per-install salt) from the master password.
- **FR-002**: The master password MUST be resolved in this order: `SHARPCOREDB_PASSWORD` → add-on option
  `database_password` → `<data>/master.key` → generate-and-store → unlock prompt.
- **FR-003**: A generated or remembered master password MUST be written to `<data>/master.key` with
  owner-only permissions (`0600` on Unix) and MUST be reported in Settings (path + origin).
- **FR-004**: When the database exists and no master password is available, the app MUST start in locked
  mode, redirect UI/API requests to `/unlock`, and never create or overwrite the database.
- **FR-005**: `/healthz` MUST stay anonymous and report `locked`; a locked but healthy process MUST NOT
  fail the container health check.
- **FR-006**: Credential precedence MUST be: UI/DB → environment → add-on options →
  `TOYOTA_CREDENTIALS_DIR` (development only, non-Production) → none.
- **FR-007**: Saving or clearing credentials MUST take effect without restarting the process.
- **FR-008**: The UI MUST offer forms for Toyota credentials and MQTT settings, mask secrets, never
  prefill passwords, and show the effective source of each value.
- **FR-009**: Logs, API responses and exception messages MUST NOT contain passwords, tokens or the
  master password.
- **FR-010**: Protection, key resolution and precedence MUST be covered by offline tests.

## Success Criteria

- **SC-001**: A new operator reaches a working sync using only the UI (credentials + key handling) in
  under 5 minutes.
- **SC-002**: No plaintext credential appears in `/data` outside the encrypted `.scdb`.
- **SC-003**: Restarting the container with the key file present needs no UI interaction (0 clicks).
- **SC-004**: Changing credentials in the UI affects the next sync cycle (≤ 1 polling interval).

## Assumptions

- The data volume is trusted when it holds a generated key file; operators wanting stronger isolation set
  `SHARPCOREDB_PASSWORD` and delete `master.key`.
- One dashboard user; multi-user password management is out of scope.
- `C:\Credentials` is a developer convenience, never auto-detected in production.

