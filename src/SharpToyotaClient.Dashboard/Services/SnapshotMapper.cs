using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Turns the several MyToyota responses (electric, telemetry, location, vehicle status, climate) into
/// one <see cref="SnapshotRecord"/>. Pure and deterministic so it can be unit tested without a network.
/// </summary>
public static class SnapshotMapper
{
    /// <summary>Builds a snapshot from the individual API responses.</summary>
    /// <param name="vin">The vehicle the responses belong to.</param>
    /// <param name="electric">EV payload, may be <see langword="null"/> when the car reports nothing.</param>
    /// <param name="telemetry">Telemetry payload (odometer/range).</param>
    /// <param name="location">Location payload.</param>
    /// <param name="status">Vehicle status payload (doors/windows/lock).</param>
    /// <param name="climate">Climate status payload.</param>
    /// <param name="source">sync, manual or command.</param>
    /// <param name="now">Clock override for tests.</param>
    public static SnapshotRecord Map(
        string vin,
        ElectricResponseModel? electric,
        TelemetryStatusResponseModel? telemetry,
        LocationResponseModel? location,
        RemoteStatusResponseModel? status,
        ClimateStatusResponseModel? climate,
        string source = "sync",
        DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var electricPayload = electric?.payload;
        var telemetryPayload = telemetry?.payload;
        var locationPayload = location?.payload?.vehicleLocation;
        var doors = MapDoors(status?.payload?.doors);
        var windows = MapWindows(status?.payload?.windows);

        var captured = Units.ParseTimestamp(electricPayload?.lastUpdateTimestamp)
            ?? Units.ParseTimestamp(telemetryPayload?.timestamp)
            ?? Units.ParseTimestamp(locationPayload?.locationAcquisitionDatetime)
            ?? Units.ParseTimestamp(status?.payload?.lastUpdateTimestamp)
            ?? timestamp;

        return new SnapshotRecord
        {
            Id = SnapshotId.New(timestamp),
            Vin = vin,
            CapturedUtc = captured,
            StoredUtc = timestamp,
            Source = source,
            BatteryLevel = electricPayload?.batteryLevel,
            EvRangeKm = Units.Round(Units.ToKilometres(electricPayload?.evRange?.value, electricPayload?.evRange?.unit)),
            OdometerKm = Units.Round(Units.ToKilometres(telemetryPayload?.odometer?.value, telemetryPayload?.odometer?.unit)),
            ChargingStatus = electricPayload?.chargingStatus,
            MinutesToFull = electricPayload?.remainingChargeTime,
            ClimateOn = IsClimateOn(climate),
            ClimateTargetC = climate?.payload?.targetTemperature?.value,
            Locked = doors.Locked,
            OpenDoors = doors.Open,
            OpenWindows = windows,
            Latitude = locationPayload?.latitude,
            Longitude = locationPayload?.longitude,
            LocationName = locationPayload?.displayName,
        };
    }

    /// <summary>Combines door lock/open states into one overall lock flag plus a list of open components.</summary>
    public static (bool? Locked, IReadOnlyList<string> Open) MapDoors(VehicleDoors? doors)
    {
        if (doors is null)
        {
            return (null, []);
        }

        var components = new (string Name, DoorState? State)[]
        {
            ("driver", doors.driver),
            ("passenger", doors.passenger),
            ("rearLeft", doors.rearLeft),
            ("rearRight", doors.rearRight),
            ("trunk", doors.rearBack),
            ("hood", doors.hood),
        };

        var open = new List<string>();
        bool? locked = null;

        foreach (var (name, state) in components)
        {
            if (state is null)
            {
                continue;
            }

            if (string.Equals(state.openStatus?.status, "OPEN", StringComparison.OrdinalIgnoreCase))
            {
                open.Add(name);
            }

            var lockStatus = state.lockStatus?.status;
            if (string.Equals(lockStatus, "UNLOCKED", StringComparison.OrdinalIgnoreCase))
            {
                locked = false;
            }
            else if (string.Equals(lockStatus, "LOCKED", StringComparison.OrdinalIgnoreCase) && locked is not false)
            {
                locked = true;
            }
        }

        return (locked, open);
    }

    /// <summary>Names of the windows reported as open.</summary>
    public static IReadOnlyList<string> MapWindows(VehicleWindows? windows)
    {
        if (windows is null)
        {
            return [];
        }

        var components = new (string Name, ComponentState? State)[]
        {
            ("driver", windows.driver),
            ("passenger", windows.passenger),
            ("rearLeft", windows.rearLeft),
            ("rearRight", windows.rearRight),
        };

        return components
            .Where(component => string.Equals(component.State?.status, "OPEN", StringComparison.OrdinalIgnoreCase))
            .Select(component => component.Name)
            .ToList();
    }

    /// <summary>True when the climate status reports a running system.</summary>
    public static bool? IsClimateOn(ClimateStatusResponseModel? climate)
    {
        var status = climate?.payload?.status;
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        return status.ToUpperInvariant() switch
        {
            "ON" or "RUNNING" or "ACTIVE" or "STARTED" => true,
            "OFF" or "STOPPED" or "INACTIVE" => false,
            _ => null,
        };
    }
}
