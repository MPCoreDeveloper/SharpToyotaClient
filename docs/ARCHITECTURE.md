# Architecture Overview

> **Scope:** this document describes the **client library**. The dashboard's components, data flow,
> SharpCoreDB schema and MQTT design are documented in
> [DASHBOARD-ARCHITECTURE.md](DASHBOARD-ARCHITECTURE.md).

## Project Structure

The SharpToyotaClient is a .NET 11 / C# 15 client library for interacting with Toyota's MyToyota API.

```
SharpToyotaClient/
â”œâ”€â”€ src/
â”‚   â””â”€â”€ SharpToyotaClient/
â”‚       â”œâ”€â”€ Interfaces/              # Public API contracts
â”‚       â”œâ”€â”€ Models/                  # API response/request models
â”‚       â”œâ”€â”€ Services/                # Core business logic
â”‚       â”œâ”€â”€ Exceptions/              # Custom exception types
â”‚       â”œâ”€â”€ Configuration/           # Configuration classes
â”‚       â””â”€â”€ MyToyotaClient.cs        # Main public API entry point
â”œâ”€â”€ tests/
â”‚   â””â”€â”€ SharpToyotaClient.Tests/ # Unit and integration tests
â”œâ”€â”€ samples/
â”‚   â””â”€â”€ SharpToyotaClient.Demo.ConsoleApp/ # Example usage
â””â”€â”€ docs/                            # Documentation
```

## Core Components

### IMyToyotaClient
The main interface and entry point for all client operations.

**Key Features:**
- Fluent configuration API (`UseCredentials`, `UseLogger`, `UseTimeout`, etc.)
- Async operations for all API calls
- Full cancellation token support
- Token caching support

### Models
Contains all request/response models for the MyToyota API:
- `VehiclesModel` - Vehicle information
- `ElectricResponseModel` - EV battery status
- `LocationResponseModel` - Vehicle location
- `ClimateControlResponseModel` - Climate control operations
- `RemoteCommandResponseModel` - Remote vehicle commands
- And many more...

### Services
Internal services handling:
- HTTP communication with the MyToyota API
- Authentication and token management
- Request/response serialization
- Error handling and retry logic

## Design Principles

1. **Async-First**: All I/O operations are async with proper `CancellationToken` support
2. **Fluent Configuration**: Builder pattern for easy client configuration
3. **Type-Safe**: Strong typing for all API contracts
4. **Error Handling**: Custom exceptions for different failure scenarios
5. **Extensibility**: Dependency injection friendly architecture

## Authentication Flow

```
1. Create client with credentials: client.UseCredentials(username, password)
2. Call LoginAsync() to authenticate
3. Tokens are cached (configurable) for subsequent API calls
4. All subsequent API calls use the cached token
```

## API Categories

### Vehicle Information
- `GetVehiclesAsync()` - List all associated vehicles

### Electric/EV Status
- `GetElectricAsync()` - EV battery and charging info
- `GetElectricRealtimeStatusAsync()` - Real-time EV status
- `SendChargingCommandAsync()` - Charge-now / scheduled charging commands

### Climate Control
- `GetClimateSettingsAsync()` - Current climate settings
- `GetClimateStatusAsync()` - Current climate control status
- `StartClimateControlAsync()` - Start climate control
- `StopClimateControlAsync()` - Stop climate control
- `RefreshClimateStatusAsync()` - Refresh climate status

### Remote Commands
- `SendRemoteCommandAsync()` - Lock, unlock, start engine, etc.

### Vehicle Status
- `GetLocationAsync()` - Vehicle GPS location
- `GetLockStatusAsync()` - Door/trunk lock status
- `GetHealthStatusAsync()` - Vehicle health diagnostics
- `GetTelemetryStatusAsync()` - Telemetry data

### Trip & Service History
- `GetTripsAsync()` - Trip history with optional route data
- `GetServiceHistoryAsync()` - Service and maintenance records

### Battery & Location Monitor
- `MonitorDrivingTelemetryAsync()` - Adaptive SOC/range + location polling (frequent while driving, minimal & non-waking while parked to protect the 12V battery)

### Other
- `GetNotificationsAsync()` - Recent notifications
- `GetRemoteStatusAsync()` - Vehicle status (migrated `/v1/vehicle/status`)
- `RefreshRemoteStatusAsync()` - "Wake" the vehicle before a status read

## Configuration Options

```csharp
var client = new MyToyotaClient()
    .UseCredentials("username", "password")
    .UseTimeout(30)                              // API timeout in seconds
    .UseTokenCaching(true)                       // Cache tokens for reuse
    .UseTokenCacheFilename("tokens.json")        // Custom cache location
    .UseLogger(msg => Console.WriteLine(msg));   // Custom logging
```

## Thread Safety

The client is designed to be used as a singleton or long-lived instance. It is thread-safe for concurrent API calls.

## Token Caching

By default, tokens are cached to a file to avoid unnecessary login calls. Configure with:
- `UseTokenCaching(bool)` - Enable/disable token caching
- `UseTokenCacheFilename(string)` - Set custom cache file location

## Error Handling

The library throws custom exceptions for different scenarios:
- `AuthenticationException` - Login or token validation failed
- `ApiException` - API returned an error
- `OperationCanceledException` - Operation was cancelled
- `TimeoutException` - Operation exceeded timeout

## Performance Considerations

- Token caching reduces login overhead
- Batch operations where possible
- Use appropriate timeout values for your use case
- Cancel operations that are no longer needed

## Dashboard application (2.0)

`src/SharpToyotaClient.Dashboard` is a Blazor Web App that consumes this library; the library itself
stays UI-agnostic.

```text
SharpToyotaClient.Dashboard/
|-- Program.cs                 # composition root: DI, SafeWebCore, auth, endpoints
|-- Components/                # App/Routes, layout, pages (Overview, Trips, Statistics, Settings, Login)
|-- Data/                      # SharpCoreDB database, schema, repositories, secret protection
|-- Services/                  # ToyotaSession, SyncCoordinator, credential store, mappers, CSV, HA MQTT
|-- Endpoints/                 # /healthz and the JSON API
`-- Security/                  # optional cookie login
```

Runtime shape:

```text
Blazor UI --+
JSON API  --+--> repositories --> DashboardDatabase (single IDatabase + semaphore) --> toyotaclient.scdb
Sync worker--+                         ^
                                       |
HomeAssistantPublisher --> MQTT discovery/state
```

- `SyncCoordinator` serialises cycles and owns the Toyota conversation (`ToyotaSession`, which signs in
  on demand and retries once after a token expiry).
- `SnapshotMapper`/`TripMapper` are pure functions, which is why the dashboard test suite runs fully
  offline against a temporary SharpCoreDB file.
- Data flow is one-way: Toyota → snapshot/trip rows → UI and MQTT. Commands are the only write-back and
  are opt-in (`ENABLE_REMOTE_COMMANDS`).

See [DASHBOARD.md](DASHBOARD.md), [DOCKER.md](DOCKER.md) and [HOME_ASSISTANT.md](HOME_ASSISTANT.md).
