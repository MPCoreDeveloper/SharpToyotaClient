using System.Text.Json.Serialization;

namespace SharpToyotaClient.Models
{
    public class ElectricResponseModel
    {
        public Status? status { get; set; }
        public ElectricPayload? payload { get; set; }
    }

    public class ElectricPayload
    {
        public string? chargingStatus { get; set; }
        public int? batteryLevel { get; set; }
        public RangeValue? evRange { get; set; }
        public RangeValue? evRangeWithAc { get; set; }
        public bool? canSetNextChargingEvent { get; set; }
        public int? fuelLevel { get; set; }
        public RangeValue? fuelRange { get; set; }
        public string? lastUpdateTimestamp { get; set; }
        public int? remainingChargeTime { get; set; }
        public List<object>? chargingSchedules { get; set; }
        public NextChargingEvent? nextChargingEvent { get; set; }
    }

    /// <summary>
    /// The next scheduled charging event reported by the vehicle.
    /// </summary>
    public class NextChargingEvent
    {
        public string? eventType { get; set; }
        public string? timestamp { get; set; }
    }

    /// <summary>
    /// Response for an electric charging command (<c>POST /v1/global/remote/electric/command</c>);
    /// <c>payload.returnCode == "000000"</c> means the command was accepted.
    /// </summary>
    public class ElectricCommandResponseModel
    {
        public object? status { get; set; }
        public ClimateControlPayload? payload { get; set; }
    }

    /// <summary>
    /// Request body for <c>POST /v1/global/remote/electric/command</c>.
    /// </summary>
    public class NextChargeSettings
    {
        /// <summary>
        /// One of <c>CHARGE_NOW</c>, <c>RESERVE_CHARGE</c> or <c>SET_CHARGING_TIME</c>.
        /// </summary>
        public string command { get; set; } = "CHARGE_NOW";
        public ReservationCharge? reservationCharge { get; set; }
    }

    /// <summary>
    /// Optional schedule attached to a reserve/next-charge command.
    /// </summary>
    public class ReservationCharge
    {
        /// <summary>Charging-schedule type, e.g. <c>startOnly</c> or <c>startEnd</c>.</summary>
        public string? chargeType { get; set; }
        /// <summary>Day of the week, e.g. <c>THURSDAY</c>.</summary>
        public string? day { get; set; }
        public ChargeTime? startTime { get; set; }
        public ChargeTime? endTime { get; set; }
    }

    public class ChargeTime
    {
        public int hour { get; set; }
        public int minute { get; set; }
    }

    /// <summary>
    /// Commands accepted by <see cref="ElectricCommandResponseModel"/>'s endpoint.
    /// </summary>
    public enum ElectricChargeCommandType
    {
        ChargeNow,
        ReserveCharge,
        SetChargingTime
    }

    public class RangeValue
    {
        public object? value { get; set; } // Changed to object? to handle string/double
        public string? unit { get; set; }
    }

    /// <summary>
    /// Represents the detailed status of a realtime electric status request
    /// </summary>
    public record RealtimeStatus
    {
        /// <summary>
        /// Detailed status information including response messages
        /// </summary>
        public RealtimeStatusStatus? status { get; init; }

        /// <summary>
        /// Payload containing request information
        /// </summary>
        public RealtimeStatusPayload? payload { get; init; }
    }

    /// <summary>
    /// Contains status information about the realtime request
    /// </summary>
    public record RealtimeStatusStatus
    {
        /// <summary>
        /// Service identifier for the request
        /// </summary>
        public object? serviceIdentifier { get; init; }

        /// <summary>
        /// Collection of messages related to the status
        /// </summary>
        public List<RealtimeStatusMessage> messages { get; init; } = [];
    }

    /// <summary>
    /// Contains detailed message information for a realtime status response
    /// </summary>
    public record RealtimeStatusMessage
    {
        /// <summary>
        /// Response code from the service
        /// </summary>
        public string? responseCode { get; init; }

        /// <summary>
        /// Brief description of the message
        /// </summary>
        public string? description { get; init; }

        /// <summary>
        /// Detailed description of the message
        /// </summary>
        public string? detailedDescription { get; init; }
    }

    /// <summary>
    /// Contains payload information for a realtime status request
    /// </summary>
    public record RealtimeStatusPayload
    {
        /// <summary>
        /// Application request number for tracking
        /// </summary>
        public string? appRequestNo { get; init; }

        /// <summary>
        /// Return code indicating the result of the request
        /// </summary>
        public string? returnCode { get; init; }
    }

    public class LocationResponseModel
    {
        public object? status { get; set; } // Changed to object?
        public object? code { get; set; }   // Changed to object?
        public LocationPayload? payload { get; set; }
    }

    public class LocationPayload
    {
        public VehicleLocation? vehicleLocation { get; set; }
    }

    public class VehicleLocation
    {
        public double latitude { get; set; }
        public double longitude { get; set; }
        public string? displayName { get; set; }
        public string? locationAcquisitionDatetime { get; set; }
    }

    public class HealthStatusResponseModel
    {
        public object? status { get; set; } // Changed to object?
        public HealthPayload? payload { get; set; }
    }

    public class HealthPayload
    {
        public List<object> quantityOfEngOilIcon { get; set; } = new List<object>();
        public List<object> warning { get; set; } = new List<object>();
        public string? wnglastUpdTime { get; set; }
    }

    public class TelemetryStatusResponseModel
    {
        public object? status { get; set; } // Changed to object?
        public TelemetryPayload? payload { get; set; }
    }

    public class TelemetryPayload
    {
        public RangeValue? distanceToEmpty { get; set; }
        public RangeValue? odometer { get; set; }
        public string? timestamp { get; set; }
    }

    public class NotificationsResponseModel
    {
        public Status? status { get; set; }
        public List<object>? payload { get; set; }
    }

    /// <summary>
    /// Response for the migrated vehicle-status read (<c>GET /v1/vehicle/status</c>).
    /// Toyota retired <c>/v1/global/remote/status</c> in mid-2026 (AWS SigV4, APIGW-403); the new
    /// payload is directly typed (per-component lock/open/light state) instead of the old
    /// category/section/value blob, and no longer carries location/telemetry data.
    /// </summary>
    public class RemoteStatusResponseModel
    {
        public object? status { get; set; }
        public VehicleStatusPayload? payload { get; set; }
    }

    public class VehicleStatusPayload
    {
        public string? vin { get; set; }
        public string? lastUpdateTimestamp { get; set; }
        public string? overallStatus { get; set; }
        public int? overallWarningCounts { get; set; }
        public bool? leftHandDrive { get; set; }
        public VehicleDoors? doors { get; set; }
        public VehicleWindows? windows { get; set; }
    }

    public class VehicleDoors
    {
        public DoorState? driver { get; set; }
        public DoorState? passenger { get; set; }
        public DoorState? rearLeft { get; set; }
        public DoorState? rearRight { get; set; }
        public DoorState? rearBack { get; set; }
        public DoorState? hood { get; set; }
    }

    public class DoorState
    {
        public ComponentState? lockStatus { get; set; }
        public ComponentState? openStatus { get; set; }
    }

    public class VehicleWindows
    {
        public ComponentState? driver { get; set; }
        public ComponentState? passenger { get; set; }
        public ComponentState? rearLeft { get; set; }
        public ComponentState? rearRight { get; set; }
    }

    public class ComponentState
    {
        public string? status { get; set; }
        public string? lastUpdateTimestamp { get; set; }
    }

    /// <summary>
    /// Acknowledgement for the vehicle-status wake (<c>POST /v1/remote/status</c>);
    /// <c>payload.returnCode == "000000"</c> means the wake was accepted.
    /// </summary>
    public class RemoteStatusRefreshResponseModel
    {
        public object? status { get; set; }
        public ClimateControlPayload? payload { get; set; }
    }

    public class ServiceHistoryResponseModel
    {
        public Status? status { get; set; }
        public ServiceHistoryPayload? payload { get; set; }
    }

    public class ServiceHistoryPayload
    {
        public List<ServiceHistory>? serviceHistories { get; set; }
    }

    public class ServiceHistory
    {
        public string? serviceDate { get; set; }
        public object? mileage { get; set; } // Changed to object?
        public string? unit { get; set; }
        public string? serviceCategory { get; set; }
        public string? serviceProvider { get; set; }
        public string? serviceHistoryId { get; set; }
    }

    // --- Trips ---
    // Migrated payload shape (2026): "payload" is now an object {from, to, trips, summary, _metadata,
    // route} instead of the old bare list of trips.

    public class TripsResponseModel
    {
        public object? status { get; set; }
        public TripsPayload? payload { get; set; }
    }

    public class TripsPayload
    {
        public string? from { get; set; }
        public string? to { get; set; }
        public List<Trip>? trips { get; set; }
        public List<TripSummaryItem>? summary { get; set; }
        [JsonPropertyName("_metadata")]
        public TripsMetadata? metadata { get; set; }
        public TripRoute? route { get; set; }
    }

    public class Trip
    {
        public string? id { get; set; }
        public int? category { get; set; }
        public TripSummary? summary { get; set; }
        public TripScores? scores { get; set; }
        public List<TripBehaviour>? behaviours { get; set; }
        public TripHdc? hdc { get; set; }
        public List<TripRoute>? route { get; set; }
    }

    /// <summary>
    /// Response of <c>GET /v1/trips/{trip_id}</c>, the only endpoint that still returns the GPS track
    /// of a trip since the list endpoint stopped including routes (2026-09-30).
    /// </summary>
    public class TripDetailResponseModel
    {
        public Trip? payload { get; set; }
    }

    public class TripSummary
    {
        public int? length { get; set; }
        public int? duration { get; set; }
        public int? durationIdle { get; set; }
        public List<string>? countries { get; set; }
        public double? maxSpeed { get; set; }
        public double? averageSpeed { get; set; }
        public int? lengthOverspeed { get; set; }
        public int? durationOverspeed { get; set; }
        public int? lengthHighway { get; set; }
        public int? durationHighway { get; set; }
        public double? fuelConsumption { get; set; }
        public double? startLat { get; set; }
        public double? startLon { get; set; }
        public string? startTs { get; set; }
        public double? endLat { get; set; }
        public double? endLon { get; set; }
        public string? endTs { get; set; }
        public bool? nightTrip { get; set; }
    }

    public class TripScores
    {
        [JsonPropertyName("global")]
        public int? globalScore { get; set; }
        public int? acceleration { get; set; }
        public int? braking { get; set; }
        public int? advice { get; set; }
        public int? constantSpeed { get; set; }
    }

    public class TripBehaviour
    {
        public string? ts { get; set; }
        public string? type { get; set; }
        public List<CoachingMsgParam>? coachingMsgParams { get; set; }
    }

    public class CoachingMsgParam
    {
        public string? name { get; set; }
        public string? unit { get; set; }
        public int? value { get; set; }
    }

    public class TripHdc
    {
        public int? evTime { get; set; }
        public int? evDistance { get; set; }
        public int? chargeTime { get; set; }
        public int? chargeDist { get; set; }
        public int? ecoTime { get; set; }
        public int? ecoDist { get; set; }
        public int? powerTime { get; set; }
        public int? powerDist { get; set; }
    }

    public class TripRoute
    {
        public double? lat { get; set; }
        public double? lon { get; set; }
        public bool? overspeed { get; set; }
        public bool? highway { get; set; }
        public int? indexInPoints { get; set; }
        public int? mode { get; set; }
        public bool? isEv { get; set; }
    }

    public class TripSummaryItem
    {
        public int? year { get; set; }
        public int? month { get; set; }
        public TripSummary? summary { get; set; }
        public TripScores? scores { get; set; }
        public TripHdc? hdc { get; set; }
        public List<TripHistogram>? histograms { get; set; }
    }

    public class TripHistogram
    {
        public int? year { get; set; }
        public int? month { get; set; }
        public int? day { get; set; }
        public TripSummary? summary { get; set; }
        public TripScores? scores { get; set; }
        public TripHdc? hdc { get; set; }
    }

    public class TripsMetadata
    {
        public TripsPagination? pagination { get; set; }
        public List<TripSortedBy>? sortedBy { get; set; }
    }

    public class TripsPagination
    {
        public int? limit { get; set; }
        public int? offset { get; set; }
        public object? previousOffset { get; set; }
        public int? nextOffset { get; set; }
        public int? currentPage { get; set; }
        public int? totalCount { get; set; }
        public int? pageCount { get; set; }
    }

    public class TripSortedBy
    {
        public string? field { get; set; }
        public string? order { get; set; }
    }

    // --- Climate Control ---

    public class ClimateSettingsResponseModel
    {
        public object? status { get; set; }
        public ClimateSettingsPayload? payload { get; set; }
    }

    public class ClimateSettingsPayload
    {
        public int? duration { get; set; }
        public ClimateTemperature? temperature { get; set; }
        public ClimateHeatingOptions? heatingOptions { get; set; }
        public ClimateSeatOptions? seatOptions { get; set; }
    }

    public class ClimateHeatingOptions
    {
        public string? frontDefroster { get; set; }
        public string? rearDefogger { get; set; }
        public string? steeringHeater { get; set; }
    }

    public class ClimateSeatOptions
    {
        public string? driverSeat { get; set; }
        public string? passengerSeat { get; set; }
        public string? rearDriverSeat { get; set; }
        public string? rearPassengerSeat { get; set; }
    }

    public class ClimateTemperature
    {
        public double? value { get; set; }
        public string? unit { get; set; }
    }

    public class ClimateStatusResponseModel
    {
        public object? status { get; set; }
        public ClimateStatusPayload? payload { get; set; }
    }

    public class ClimateStatusPayload
    {
        public string? status { get; set; }
        public string? startedAt { get; set; }
        public string? updatedAt { get; set; }
        public int? duration { get; set; }
        public ClimateTemperature? currentTemperature { get; set; }
        public ClimateTemperature? targetTemperature { get; set; }
        public ClimateHeatingOptions? heatingOptions { get; set; }
        public ClimateSeatOptions? seatOptions { get; set; }
    }

    public class ClimateControlResponseModel
    {
        public object? status { get; set; }
        public ClimateControlPayload? payload { get; set; }
    }

    /// <summary>
    /// Optional settings for <c>POST /v2/remote/climate-control</c> ("start" with a full
    /// configuration instead of the car's last-saved settings).
    /// </summary>
    public class ClimateControlSettings
    {
        /// <summary>Programmed run duration in minutes; <c>null</c> = car's saved default.</summary>
        public int? duration { get; set; }
        /// <summary>Target cabin temperature, e.g. <c>21</c>.</summary>
        public double? temperature { get; set; }
        /// <summary>Temperature unit, e.g. <c>C</c> or <c>F</c>.</summary>
        public string? temperatureUnit { get; set; }
        public ClimateHeatingOptions? heatingOptions { get; set; }
        public ClimateSeatOptions? seatOptions { get; set; }
        /// <summary>Persist these settings as the car's defaults.</summary>
        public bool? saveSettings { get; set; }
    }

    public class ClimateControlPayload
    {
        public string? appRequestNo { get; set; }
        public string? returnCode { get; set; }
    }

    // --- Remote Command ---

    public class RemoteCommandResponseModel
    {
        public object? status { get; set; }
        public RemoteCommandPayload? payload { get; set; }
    }

    public class RemoteCommandPayload
    {
        public string? appRequestNo { get; set; }
        public string? returnCode { get; set; }
    }

    // --- Vehicle Association (REMOVED: retired by Toyota in 2026, HTTP 403) ---

    // --- Driving Statistics (REMOVED: retired by Toyota in 2026, HTTP 403) ---

    // --- Lock Status ---

    public class LockStatusResponseModel
    {
        public object? status { get; set; }
        public LockStatusPayload? payload { get; set; }
    }

    public class LockStatusPayload
    {
        public string? overallLockState { get; set; }
        public string? lastUpdated { get; set; }
        public List<DoorLockStatus>? doors { get; set; }
        public TrunkLockStatus? trunk { get; set; }
    }

    public class DoorLockStatus
    {
        public string? door { get; set; }
        public string? lockState { get; set; }
        public string? openState { get; set; }
    }

    public class TrunkLockStatus
    {
        public string? lockState { get; set; }
        public string? openState { get; set; }
    }
}