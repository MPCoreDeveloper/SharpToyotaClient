namespace SharpToyotaClient.Models;

/// <summary>
/// State of the vehicle relevant to the driving-telemetry monitor.
/// </summary>
public enum VehicleDriveMode
{
    /// <summary>Initial state before enough data has been collected.</summary>
    Unknown,
    /// <summary>Vehicle is parked (odometer stable) and not charging.</summary>
    Parked,
    /// <summary>Vehicle is moving (odometer is changing between polls).</summary>
    Driving,
    /// <summary>Vehicle is connected to a charger.</summary>
    Charging
}

/// <summary>
/// A single snapshot produced by <see cref="Interfaces.IMyToyotaClient.MonitorDrivingTelemetryAsync"/>:
/// the battery SOC/range the car reports plus the current geo location, tagged with the derived
/// vehicle mode.
/// </summary>
public sealed record DrivingTelemetrySnapshot
{
    public VehicleDriveMode Mode { get; init; } = VehicleDriveMode.Unknown;
    public int? BatteryLevelPercent { get; init; }
    public RangeValue? Range { get; init; }
    public RangeValue? RangeWithAc { get; init; }
    public string? ChargingStatus { get; init; }
    public string? LastUpdateTimestamp { get; init; }
    public VehicleLocation? Location { get; init; }
    public RangeValue? Odometer { get; init; }
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Polling policy for <see cref="Interfaces.IMyToyotaClient.MonitorDrivingTelemetryAsync"/>.
/// </summary>
/// <remarks>
/// The monitor never wakes the vehicle while it is parked or charging — it only reads the gateway
/// cache — so the 12V battery is not drained when the car isn't on a charger. While the vehicle is
/// moving it polls more often, and optionally sends a remote wake
/// (<see cref="WakeVehicleWhileDriving"/>) to obtain fresher values.
/// </remarks>
public sealed class DrivingTelemetryOptions
{
    /// <summary>Poll interval while the vehicle is moving. Default: 30 seconds.</summary>
    public TimeSpan PollingIntervalWhileDriving { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Poll interval while the vehicle is charging. Default: 2 minutes.</summary>
    public TimeSpan PollingIntervalWhileCharging { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Poll interval while parked and not charging. Default: 10 minutes.</summary>
    public TimeSpan PollingIntervalWhileParked { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// When the vehicle is moving, send a remote wake (<c>POST /v1/remote/status</c>) before each
    /// read so the reported SOC/range/location are fresher. Off by default because waking uses the
    /// car's 12V battery.
    /// </summary>
    public bool WakeVehicleWhileDriving { get; set; }
}