using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.HomeAssistant;

/// <summary>Describes one state-backed Home Assistant entity.</summary>
/// <param name="Component">Home Assistant component.</param>
/// <param name="ObjectId">Stable object id.</param>
/// <param name="Name">Friendly name.</param>
/// <param name="DeviceClass">Optional device class.</param>
/// <param name="Unit">Optional unit of measurement.</param>
/// <param name="StateClass">Optional state class (measurement / total_increasing).</param>
public sealed record EntitySpec(
    string Component,
    string ObjectId,
    string Name,
    string? DeviceClass = null,
    string? Unit = null,
    string? StateClass = null);

/// <summary>The entity catalogue for one vehicle and the payload builders that use it.</summary>
public static partial class HomeAssistantDiscovery
{
    /// <summary>Sensors published for every vehicle.</summary>
    public static readonly EntitySpec[] Sensors =
    [
        new("sensor", "battery_level", "Battery level", "battery", "%", "measurement"),
        new("sensor", "ev_range", "Electric range", "distance", "km", "measurement"),
        new("sensor", "odometer", "Odometer", "distance", "km", "total_increasing"),
        new("sensor", "charging_status", "Charging status"),
        new("sensor", "minutes_to_full", "Minutes to full", "duration", "min", "measurement"),
        new("sensor", "charging_power_kw", "Charging power", "power", "kW", "measurement"),
        new("sensor", "climate_target", "Climate target", "temperature", "°C", "measurement"),
        // Outside temperature: written by the weather probe or the <base>/<vin>/input/ambient_temperature topic.
        new("sensor", "ambient_temperature", "Outside temperature", "temperature", "°C", "measurement"),
        new("sensor", "location_name", "Location"),
        // EV energy accounting (derived from state of charge; see EvEnergy).
        new("sensor", "kwh_per_100km", "Consumption", null, "kWh/100 km", "measurement"),
        new("sensor", "charging_loss_pct", "Charging loss", null, "%", "measurement"),
        new("sensor", "energy_cost_per_100km", "Energy cost", null, "€/100 km", "measurement"),
        new("sensor", "charged_kwh", "Energy charged", "energy", "kWh", "measurement"),
        new("sensor", "driven_kwh", "Energy driven", "energy", "kWh", "measurement"),
        new("sensor", "standby_kwh", "Standby drain", "energy", "kWh", "measurement"),
        new("sensor", "climate_kwh", "Climate energy", "energy", "kWh", "measurement"),
        new("sensor", "last_charge_kwh", "Last charge energy", "energy", "kWh", "measurement"),
        new("sensor", "last_charge_loss_pct", "Last charge loss", null, "%", "measurement"),
        new("sensor", "estimated_full_range", "Estimated full range", "distance", "km", "measurement"),
    ];

    /// <summary>Binary sensors published for every vehicle.</summary>
    public static readonly EntitySpec[] BinarySensors =
    [
        new("binary_sensor", "locked", "Locked", "lock"),
        new("binary_sensor", "climate_on", "Climate running", "power"),
        new("binary_sensor", "charging", "Charging", "battery_charging"),
        new("binary_sensor", "door_open", "Door open", "door"),
        new("binary_sensor", "window_open", "Window open", "window"),
    ];

    /// <summary>Builds every discovery payload for one vehicle.</summary>
    /// <param name="vehicle">The vehicle to describe.</param>
    /// <param name="options">MQTT topic configuration.</param>
    /// <param name="version">Software version reported in the device block.</param>
    /// <param name="includeCommands">Whether lock/switch/button entities are published.</param>
    public static IReadOnlyList<DiscoveredEntity> BuildEntities(
        VehicleRecord vehicle,
        MqttOptions options,
        string version,
        bool includeCommands)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(options);

        var entities = new List<DiscoveredEntity>();

        foreach (var spec in Sensors)
        {
            entities.Add(Create(vehicle, options, version, spec, new Dictionary<string, object?>
            {
                ["state_topic"] = StateTopic(options, vehicle.Vin, spec.Component, spec.ObjectId),
            }));
        }

        foreach (var spec in BinarySensors)
        {
            entities.Add(Create(vehicle, options, version, spec, new Dictionary<string, object?>
            {
                ["state_topic"] = StateTopic(options, vehicle.Vin, spec.Component, spec.ObjectId),
                ["payload_on"] = "ON",
                ["payload_off"] = "OFF",
            }));
        }

        entities.Add(Create(vehicle, options, version,
            new EntitySpec("device_tracker", "location", "Location"),
            new Dictionary<string, object?>
            {
                ["state_topic"] = StateTopic(options, vehicle.Vin, "device_tracker", "location"),
                ["source_type"] = "gps",
                ["json_attributes_topic"] = StateTopic(options, vehicle.Vin, "sensor", "location_name"),
            }));

        if (includeCommands)
        {
            entities.Add(Create(vehicle, options, version,
                new EntitySpec("lock", "lock", "Doors"),
                new Dictionary<string, object?>
                {
                    ["state_topic"] = StateTopic(options, vehicle.Vin, "lock", "state"),
                    ["command_topic"] = StateTopic(options, vehicle.Vin, "lock", "set"),
                    ["payload_lock"] = "LOCK",
                    ["payload_unlock"] = "UNLOCK",
                    ["state_locked"] = "LOCKED",
                    ["state_unlocked"] = "UNLOCKED",
                    ["icon"] = "mdi:car-door-lock",
                }));

            entities.Add(Create(vehicle, options, version,
                new EntitySpec("switch", "climate", "Climate control"),
                new Dictionary<string, object?>
                {
                    ["state_topic"] = StateTopic(options, vehicle.Vin, "switch", "climate", "state"),
                    ["command_topic"] = StateTopic(options, vehicle.Vin, "switch", "climate", "set"),
                    ["payload_on"] = "ON",
                    ["payload_off"] = "OFF",
                    ["icon"] = "mdi:air-conditioner",
                }));

            entities.Add(Create(vehicle, options, version,
                new EntitySpec("button", "refresh", "Refresh"),
                new Dictionary<string, object?>
                {
                    ["command_topic"] = StateTopic(options, vehicle.Vin, "button", "refresh", "set"),
                    ["payload_press"] = "PRESS",
                    ["icon"] = "mdi:refresh",
                }));
        }

        return entities;
    }

    /// <summary>Builds the retained state messages for one snapshot.</summary>
    /// <param name="snapshot">The newest snapshot.</param>
    /// <param name="options">MQTT topic configuration.</param>
    /// <param name="energy">Optional EV energy summary for the analytics sensors.</param>
    /// <param name="ambient">Optional newest outside temperature for <c>ambient_temperature</c>.</param>
    /// <returns>Topic/payload pairs; values that the snapshot does not carry are skipped.</returns>
    public static IReadOnlyList<(string Topic, string Payload)> BuildStateMessages(
        SnapshotRecord snapshot,
        MqttOptions options,
        EnergySummary? energy = null,
        AmbientTemperatureRecord? ambient = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(options);

        var vin = snapshot.Vin;
        var messages = new List<(string Topic, string Payload)>(32);

        void Add(string component, string objectId, string? payload)
        {
            if (!string.IsNullOrWhiteSpace(payload))
            {
                messages.Add((StateTopic(options, vin, component, objectId), payload));
            }
        }

        Add("sensor", "battery_level", Format(snapshot.BatteryLevel));
        Add("sensor", "ev_range", Format(snapshot.EvRangeKm));
        Add("sensor", "odometer", Format(snapshot.OdometerKm));
        Add("sensor", "charging_status", snapshot.ChargingStatus);
        Add("sensor", "minutes_to_full", Format(snapshot.MinutesToFull));
        Add("sensor", "charging_power_kw", Format(
            IsCharging(snapshot.ChargingStatus) && energy?.LastSessionIsOpen == true
                ? energy.LastSessionPowerKw
                : null));
        Add("sensor", "climate_target", Format(snapshot.ClimateTargetC));
        Add("sensor", "ambient_temperature", Format(ambient?.TempC));
        Add("sensor", "location_name", snapshot.LocationName);

        Add("sensor", "kwh_per_100km", Format(energy?.KwhPer100Km));
        Add("sensor", "charging_loss_pct", Format(energy?.LossPercent));
        Add("sensor", "energy_cost_per_100km", Format(energy?.CostPer100Km));
        Add("sensor", "charged_kwh", Format(energy?.ChargedKwh));
        Add("sensor", "driven_kwh", Format(energy?.DrivingKwh));
        Add("sensor", "standby_kwh", Format(energy?.StandbyKwh));
        Add("sensor", "climate_kwh", Format(energy?.ClimateKwh));
        Add("sensor", "last_charge_kwh", Format(energy?.LastSessionKwh));
        Add("sensor", "last_charge_loss_pct", Format(energy?.LastSessionLossPercent));
        Add("sensor", "estimated_full_range", Format(energy?.EstimatedFullRangeKm));

        Add("binary_sensor", "locked", OnOff(snapshot.Locked));
        Add("binary_sensor", "climate_on", OnOff(snapshot.ClimateOn));
        Add("binary_sensor", "charging", OnOff(IsCharging(snapshot.ChargingStatus)));
        Add("binary_sensor", "door_open", OnOff(snapshot.OpenDoors.Count > 0));
        Add("binary_sensor", "window_open", OnOff(snapshot.OpenWindows.Count > 0));

        if (snapshot.Latitude is not null && snapshot.Longitude is not null)
        {
            Add("device_tracker", "location",
                string.Create(CultureInfo.InvariantCulture, $"{snapshot.Latitude.Value:0.######},{snapshot.Longitude.Value:0.######}"));
        }

        if (snapshot.Locked is not null)
        {
            Add("lock", "state", snapshot.Locked.Value ? "LOCKED" : "UNLOCKED");
        }

        if (snapshot.ClimateOn is not null)
        {
            messages.Add((StateTopic(options, vin, "switch", "climate", "state"),
                snapshot.ClimateOn.Value ? "ON" : "OFF"));
        }

        return messages;
    }

    /// <summary>Availability payload for a vehicle.</summary>
    public static string AvailabilityPayload(bool online) => online ? "online" : "offline";

    /// <summary>Topic of the full JSON state dump for one vehicle.</summary>
    public static string StateDumpTopic(MqttOptions options, string vin) =>
        $"{options.BaseTopic}/{vin}/state";

    /// <summary>
    /// Full retained JSON dump of everything the dashboard knows about a vehicle, including the
    /// derived energy analysis and the newest outside temperature. It is the "maximum freedom" topic
    /// for Node-RED, HA templates or any other consumer that wants more than the individual
    /// discovery sensors.
    /// </summary>
    /// <param name="snapshot">The newest snapshot.</param>
    /// <param name="energy">Optional EV energy summary.</param>
    /// <param name="vehicle">Optional vehicle metadata (display name and model).</param>
    /// <param name="ambient">Optional newest outside temperature reading.</param>
    public static string BuildStateDump(
        SnapshotRecord snapshot,
        EnergySummary? energy,
        VehicleRecord? vehicle = null,
        AmbientTemperatureRecord? ambient = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var payload = new Dictionary<string, object?>
        {
            ["schema"] = 1,
            ["vin"] = snapshot.Vin,
            ["name"] = vehicle?.DisplayName,
            ["model"] = vehicle?.Model,
            ["capturedUtc"] = snapshot.CapturedUtc,
            ["storedUtc"] = snapshot.StoredUtc,
            ["source"] = snapshot.Source,
            ["batteryLevel"] = snapshot.BatteryLevel,
            ["evRangeKm"] = snapshot.EvRangeKm,
            ["odometerKm"] = snapshot.OdometerKm,
            ["chargingStatus"] = snapshot.ChargingStatus,
            ["minutesToFull"] = snapshot.MinutesToFull,
            ["climateOn"] = snapshot.ClimateOn,
            ["climateTargetC"] = snapshot.ClimateTargetC,
            ["locked"] = snapshot.Locked,
            ["openDoors"] = snapshot.OpenDoors,
            ["openWindows"] = snapshot.OpenWindows,
            ["latitude"] = snapshot.Latitude,
            ["longitude"] = snapshot.Longitude,
            ["locationName"] = snapshot.LocationName,
            ["energy"] = energy is null ? null : new Dictionary<string, object?>
            {
                ["sessionCount"] = energy.SessionCount,
                ["chargedKwh"] = energy.ChargedKwh,
                ["meteredKwh"] = energy.MeteredKwh,
                ["lossKwh"] = energy.LossKwh,
                ["lossPercent"] = energy.LossPercent,
                ["drivingKwh"] = energy.DrivingKwh,
                ["climateKwh"] = energy.ClimateKwh,
                ["standbyKwh"] = energy.StandbyKwh,
                ["distanceKm"] = energy.DistanceKm,
                ["kwhPer100Km"] = energy.KwhPer100Km,
                ["cost"] = energy.Cost,
                ["costPer100Km"] = energy.CostPer100Km,
                ["lastSessionKwh"] = energy.LastSessionKwh,
                ["lastSessionLossPercent"] = energy.LastSessionLossPercent,
                ["lastSessionPowerKw"] = energy.LastSessionPowerKw,
                ["lastSessionIsOpen"] = energy.LastSessionIsOpen,
                ["estimatedFullRangeKm"] = energy.EstimatedFullRangeKm,
                ["computedUtc"] = energy.ComputedUtc,
            },
            ["raw"] = snapshot.RawJson,
        };

        // Only present when a reading exists; a null would render as an explicit JSON null.
        if (ambient is not null)
        {
            payload["ambientTemperatureC"] = ambient.TempC;
            payload["ambientTemperatureUtc"] = ambient.ReportedUtc;
        }

        return JsonSerializer.Serialize(payload, DumpOptions);
    }

    private static readonly JsonSerializerOptions DumpOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>True when the raw charging status means the car is actively charging.</summary>
    public static bool IsCharging(string? chargingStatus) => EvEnergy.IsCharging(chargingStatus);

    private static DiscoveredEntity Create(
        VehicleRecord vehicle,
        MqttOptions options,
        string version,
        EntitySpec spec,
        Dictionary<string, object?> specific)
    {
        var payload = new Dictionary<string, object?>
        {
            ["name"] = spec.Name,
            ["unique_id"] = $"toyota_{vehicle.Vin}_{spec.ObjectId}",
            ["availability_topic"] = AvailabilityTopic(options),
            ["device"] = new Dictionary<string, object?>
            {
                ["identifiers"] = new[] { NodeId(vehicle.Vin) },
                ["name"] = vehicle.DisplayName,
                ["manufacturer"] = "Toyota",
                ["model"] = vehicle.Model ?? "Toyota",
                ["sw_version"] = version,
            },
            ["origin"] = new Dictionary<string, object?>
            {
                ["name"] = OriginName,
                ["sw_version"] = version,
            },
        };

        if (!string.IsNullOrWhiteSpace(spec.DeviceClass))
        {
            payload["device_class"] = spec.DeviceClass;
        }

        if (!string.IsNullOrWhiteSpace(spec.Unit))
        {
            payload["unit_of_measurement"] = spec.Unit;
        }

        if (!string.IsNullOrWhiteSpace(spec.StateClass))
        {
            payload["state_class"] = spec.StateClass;
        }

        foreach (var (key, value) in specific)
        {
            payload[key] = value;
        }

        return new DiscoveredEntity(
            spec.Component,
            spec.ObjectId,
            DiscoveryTopic(options, vehicle.Vin, spec.Component, spec.ObjectId),
            JsonSerializer.Serialize(payload));
    }

    private static string? Format(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture);

    private static string? Format(double? value) =>
        value?.ToString("0.##", CultureInfo.InvariantCulture);

    private static string? OnOff(bool? value) => value switch
    {
        null => null,
        true => "ON",
        false => "OFF",
    };
}
