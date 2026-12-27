using System;
using System.Threading;
using System.Threading.Tasks;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Interfaces
{
    public interface IMyToyotaClient
    {
        IMyToyotaClient UseCredentials(string username, string password);
        IMyToyotaClient UseLogger(Action<string> logger);
        IMyToyotaClient UseTimeout(int timeoutSeconds);
        IMyToyotaClient UseBypassSslValidation(bool bypassSslValidation);
        IMyToyotaClient UseTokenCacheFilename(string tokenCacheFilename);
        IMyToyotaClient UseTokenCaching(bool useTokenCaching);

        Task<bool> LoginAsync(CancellationToken cancellationToken = default);
        Task<VehiclesModel?> GetVehiclesAsync(CancellationToken cancellationToken = default);
        Task<ElectricResponseModel?> GetElectricAsync(string vin, CancellationToken cancellationToken = default);
        Task<RealtimeStatus?> GetElectricRealtimeStatusAsync(string vin, CancellationToken cancellationToken = default);
        Task<LocationResponseModel?> GetLocationAsync(string vin, CancellationToken cancellationToken = default);
        Task<HealthStatusResponseModel?> GetHealthStatusAsync(string vin, CancellationToken cancellationToken = default);
        Task<TelemetryStatusResponseModel?> GetTelemetryStatusAsync(string vin, CancellationToken cancellationToken = default);
        Task<NotificationsResponseModel?> GetNotificationsAsync(string vin, CancellationToken cancellationToken = default);
        Task<RemoteStatusResponseModel?> GetRemoteStatusAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Triggers a remote status refresh ("wake") via <c>POST /v1/remote/status</c>.
        /// Call before <see cref="GetRemoteStatusAsync"/> to populate the gateway cache, mirroring
        /// the official MyT app. <c>payload.returnCode == "000000"</c> indicates the wake was accepted.
        /// </summary>
        Task<RemoteStatusRefreshResponseModel?> RefreshRemoteStatusAsync(string vin, CancellationToken cancellationToken = default);
        Task<ServiceHistoryResponseModel?> GetServiceHistoryAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves trip history for the vehicle within a date range. When
        /// <see cref="TripQueryOptions.Route"/> is set, every trip's GPS track is fetched from the
        /// trip-detail endpoint (the list endpoint stopped returning routes in 2026-09).
        /// </summary>
        Task<TripsResponseModel?> GetTripsAsync(string vin, DateOnly from, DateOnly to, TripQueryOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves one trip with its GPS track via <c>GET /v1/trips/{trip_id}</c>.
        /// </summary>
        Task<TripDetailResponseModel?> GetTripDetailAsync(string vin, string tripId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves the current climate settings configured on the vehicle.
        /// </summary>
        Task<ClimateSettingsResponseModel?> GetClimateSettingsAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves the current climate control status (running/stopped, cabin temperature).
        /// </summary>
        Task<ClimateStatusResponseModel?> GetClimateStatusAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Triggers a fresh climate status request from the vehicle.
        /// </summary>
        Task<ClimateControlResponseModel?> RefreshClimateStatusAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Starts climate control on the vehicle.
        /// </summary>
        Task<ClimateControlResponseModel?> StartClimateControlAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Starts climate control with explicit settings via <c>POST /v2/remote/climate-control</c>.
        /// Include only the settings you want to change; <c>null</c> members are omitted from the
        /// request body and the car falls back to its saved values.
        /// </summary>
        Task<ClimateControlResponseModel?> StartClimateControlAsync(string vin, ClimateControlSettings settings, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops climate control on the vehicle.
        /// </summary>
        Task<ClimateControlResponseModel?> StopClimateControlAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends a remote command to the vehicle (lock, unlock, engine start/stop, hazard lights, headlights, trunk).
        /// Check <see cref="RemoteServiceCapabilities"/> on the vehicle to verify support before calling.
        /// </summary>
        Task<RemoteCommandResponseModel?> SendRemoteCommandAsync(string vin, RemoteCommandType command, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves the current lock status for all doors, trunk, and windows.
        /// </summary>
        Task<LockStatusResponseModel?> GetLockStatusAsync(string vin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends a charging command to the vehicle via
        /// <c>POST /v1/global/remote/electric/command</c>:
        /// <see cref="ElectricChargeCommandType.ChargeNow"/>, <see cref="ElectricChargeCommandType.ReserveCharge"/>
        /// or <see cref="ElectricChargeCommandType.SetChargingTime"/> (the latter two accept a
        /// <paramref name="reservationCharge"/> schedule).
        /// </summary>
        Task<ElectricCommandResponseModel?> SendChargingCommandAsync(
            string vin,
            ElectricChargeCommandType command,
            ReservationCharge? reservationCharge = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Monitors the vehicle's battery SOC/range and geo location with an adaptive cadence.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The monitor polls <c>GET /v1/global/remote/electric/status</c>, <c>GET /v3/telemetry</c>
        /// (odometer) and <c>GET /v1/location</c>. Movement is detected by comparing consecutive
        /// odometer readings:
        /// </para>
        /// <list type="bullet">
        /// <item><b>Driving</b> — frequent polling (<see cref="DrivingTelemetryOptions.PollingIntervalWhileDriving"/>, default 30s) and an optional remote wake.</item>
        /// <item><b>Charging</b> — moderate polling (<see cref="DrivingTelemetryOptions.PollingIntervalWhileCharging"/>, default 2 min), no wake.</item>
        /// <item><b>Parked</b> — minimal polling (<see cref="DrivingTelemetryOptions.PollingIntervalWhileParked"/>, default 10 min) reading only the cached gateway data, never waking the car — this protects the 12V battery when the vehicle isn't on a charger.</item>
        /// </list>
        /// <para>Runs until the <paramref name="cancellationToken"/> is cancelled; every cycle invokes <paramref name="onUpdate"/>.</para>
        /// </remarks>
        Task MonitorDrivingTelemetryAsync(
            string vin,
            Func<DrivingTelemetrySnapshot, Task> onUpdate,
            DrivingTelemetryOptions? options = null,
            CancellationToken cancellationToken = default);
    }
}