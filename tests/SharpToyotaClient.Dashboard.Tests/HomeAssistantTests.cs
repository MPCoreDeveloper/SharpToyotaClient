using System.Text.Json;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.HomeAssistant;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Home Assistant discovery and state payload builders.</summary>
public sealed class HomeAssistantTests
{
    private static readonly MqttOptions Options = new()
    {
        Host = "broker",
        DiscoveryPrefix = "homeassistant",
        BaseTopic = "toyota",
        ClientId = "test",
    };

    private static VehicleRecord Vehicle(bool electric = true) => new(
        Vin: "VIN1",
        Nickname: "Yaris",
        Model: "Yaris Cross",
        Year: 2024,
        IsElectric: electric,
        SupportsClimate: true,
        SupportsRemoteLock: true,
        FirstSeenUtc: DateTimeOffset.UtcNow,
        LastSeenUtc: DateTimeOffset.UtcNow);

    private static SnapshotRecord Snapshot() => new()
    {
        Id = "S1",
        Vin = "VIN1",
        CapturedUtc = DateTimeOffset.UtcNow,
        StoredUtc = DateTimeOffset.UtcNow,
        Source = "sync",
        BatteryLevel = 78,
        EvRangeKm = 41.2,
        OdometerKm = 48211.5,
        ChargingStatus = "NOT_CHARGING",
        ClimateOn = false,
        Locked = true,
        OpenDoors = [],
        OpenWindows = [],
        Latitude = 52.0907,
        Longitude = 5.1214,
        LocationName = "Utrecht",
    };

    private static EnergySummary Energy() => new(
        SessionCount: 3,
        ChargedKwh: 48.2,
        MeteredKwh: 52.7,
        LossKwh: 4.5,
        LossPercent: 8.5,
        DrivingKwh: 41.6,
        ClimateKwh: 1.2,
        StandbyKwh: 2.4,
        DistanceKm: 226.1,
        KwhPer100Km: 18.4,
        Cost: 15.81,
        CostPer100Km: 6.99,
        LastSessionKwh: 22.4,
        LastSessionLossPercent: 7.9,
        LastSessionPowerKw: 10.8,
        EstimatedFullRangeKm: 421,
        ComputedUtc: DateTimeOffset.UtcNow);

    [Fact]
    public void Sensors_and_binary_sensors_are_published_for_every_vehicle()
    {
        var entities = HomeAssistantDiscovery.BuildEntities(Vehicle(), Options, "1.0.0", includeCommands: false);

        Assert.Equal(
            HomeAssistantDiscovery.Sensors.Length + HomeAssistantDiscovery.BinarySensors.Length + 1,
            entities.Count);
        Assert.Contains(entities, entity => entity.ObjectId == "battery_level" && entity.Component == "sensor");
        Assert.Contains(entities, entity => entity.ObjectId == "location" && entity.Component == "device_tracker");
        Assert.DoesNotContain(entities, entity => entity.Component == "lock");
    }

    [Fact]
    public void Command_entities_are_opt_in()
    {
        var withCommands = HomeAssistantDiscovery.BuildEntities(Vehicle(), Options, "1.0.0", includeCommands: true);

        Assert.Contains(withCommands, entity => entity.Component == "lock");
        Assert.Contains(withCommands, entity => entity.Component == "switch");
        Assert.Contains(withCommands, entity => entity.Component == "button");
    }

    [Fact]
    public void Discovery_topics_follow_the_documented_layout()
    {
        var entities = HomeAssistantDiscovery.BuildEntities(Vehicle(), Options, "1.0.0", includeCommands: false);
        var battery = entities.Single(entity => entity.ObjectId == "battery_level");

        Assert.Equal("homeassistant/sensor/toyota_vin1/battery_level/config", battery.Topic);
        Assert.Contains("\"unique_id\":\"toyota_VIN1_battery_level\"", battery.Payload, StringComparison.Ordinal);
        Assert.Contains("\"availability_topic\":\"toyota/bridge/availability\"", battery.Payload, StringComparison.Ordinal);
        Assert.Contains("\"unit_of_measurement\":\"%\"", battery.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public void State_messages_cover_values_and_skip_missing_ones()
    {
        var messages = HomeAssistantDiscovery.BuildStateMessages(Snapshot(), Options)
            .ToDictionary(pair => pair.Topic, pair => pair.Payload, StringComparer.Ordinal);

        Assert.Equal("78", messages["toyota/VIN1/sensor/battery_level"]);
        Assert.Equal("41.2", messages["toyota/VIN1/sensor/ev_range"]);
        Assert.Equal("OFF", messages["toyota/VIN1/binary_sensor/charging"]);
        Assert.Equal("ON", messages["toyota/VIN1/binary_sensor/locked"]);
        Assert.Equal("LOCKED", messages["toyota/VIN1/lock/state"]);
        Assert.Equal("OFF", messages["toyota/VIN1/switch/climate/state"]);
        Assert.Equal("52.0907,5.1214", messages["toyota/VIN1/device_tracker/location"]);
        Assert.DoesNotContain("toyota/VIN1/sensor/minutes_to_full", messages.Keys);
        Assert.DoesNotContain("toyota/VIN1/sensor/fuel_range", messages.Keys);
        Assert.DoesNotContain("toyota/VIN1/sensor/fuel_level", messages.Keys);
    }

    [Fact]
    public void Energy_sensors_are_published_when_a_summary_is_available()
    {
        var messages = HomeAssistantDiscovery.BuildStateMessages(Snapshot(), Options, Energy())
            .ToDictionary(pair => pair.Topic, pair => pair.Payload, StringComparer.Ordinal);

        Assert.Equal("18.4", messages["toyota/VIN1/sensor/kwh_per_100km"]);
        Assert.Equal("8.5", messages["toyota/VIN1/sensor/charging_loss_pct"]);
        Assert.Equal("48.2", messages["toyota/VIN1/sensor/charged_kwh"]);
        Assert.Equal("421", messages["toyota/VIN1/sensor/estimated_full_range"]);
        Assert.Equal("22.4", messages["toyota/VIN1/sensor/last_charge_kwh"]);
    }

    [Fact]
    public void Outside_temperature_is_discovered_as_a_temperature_sensor()
    {
        var entities = HomeAssistantDiscovery.BuildEntities(Vehicle(), Options, "1.0.0", includeCommands: false);
        var ambient = entities.Single(entity => entity.ObjectId == "ambient_temperature");

        Assert.Equal("sensor", ambient.Component);
        Assert.Equal("homeassistant/sensor/toyota_vin1/ambient_temperature/config", ambient.Topic);

        using var document = JsonDocument.Parse(ambient.Payload);
        var root = document.RootElement;

        Assert.Equal("temperature", root.GetProperty("device_class").GetString());
        Assert.Equal("°C", root.GetProperty("unit_of_measurement").GetString());
        Assert.Equal("measurement", root.GetProperty("state_class").GetString());
        Assert.Equal("toyota/VIN1/sensor/ambient_temperature", root.GetProperty("state_topic").GetString());
    }

    [Fact]
    public void Outside_temperature_is_published_when_a_reading_exists()
    {
        var reading = new AmbientTemperatureRecord("VIN1:weather:1", "VIN1", 7.5, DateTimeOffset.UtcNow);

        var messages = HomeAssistantDiscovery.BuildStateMessages(Snapshot(), Options, Energy(), reading)
            .ToDictionary(pair => pair.Topic, pair => pair.Payload, StringComparer.Ordinal);

        Assert.Equal("7.5", messages["toyota/VIN1/sensor/ambient_temperature"]);
    }

    [Fact]
    public void Outside_temperature_is_skipped_without_a_reading()
    {
        var messages = HomeAssistantDiscovery.BuildStateMessages(Snapshot(), Options, Energy())
            .ToDictionary(pair => pair.Topic, pair => pair.Payload, StringComparer.Ordinal);

        Assert.DoesNotContain("toyota/VIN1/sensor/ambient_temperature", messages.Keys);
    }

    [Fact]
    public void State_dump_carries_the_outside_temperature_with_its_timestamp()
    {
        var reported = new DateTimeOffset(2026, 12, 28, 9, 30, 0, TimeSpan.Zero);
        var reading = new AmbientTemperatureRecord("VIN1:weather:1", "VIN1", -2.5, reported);

        var json = HomeAssistantDiscovery.BuildStateDump(Snapshot(), Energy(), Vehicle(), reading);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal(-2.5, root.GetProperty("ambientTemperatureC").GetDouble(), 1);
        Assert.Equal(reported, root.GetProperty("ambientTemperatureUtc").GetDateTimeOffset());
    }

    [Fact]
    public void State_dump_omits_the_outside_temperature_without_a_reading()
    {
        using var document = JsonDocument.Parse(HomeAssistantDiscovery.BuildStateDump(Snapshot(), Energy(), Vehicle()));

        Assert.False(document.RootElement.TryGetProperty("ambientTemperatureC", out _));
        Assert.False(document.RootElement.TryGetProperty("ambientTemperatureUtc", out _));
    }

    [Fact]
    public void State_dump_is_valid_json_without_fuel_fields()
    {
        var json = HomeAssistantDiscovery.BuildStateDump(Snapshot(), Energy(), Vehicle());

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("VIN1", root.GetProperty("vin").GetString());
        Assert.Equal(78, root.GetProperty("batteryLevel").GetInt32());
        Assert.Equal(18.4, root.GetProperty("energy").GetProperty("kwhPer100Km").GetDouble(), 1);
        Assert.False(root.TryGetProperty("fuelLevel", out _));
        Assert.True(root.TryGetProperty("raw", out _));
    }

    [Theory]
    [InlineData("CHARGING", true)]
    [InlineData("NOT_CHARGING", false)]
    [InlineData(null, false)]
    public void Charging_detection_uses_the_raw_status(string? status, bool expected)
    {
        Assert.Equal(expected, HomeAssistantDiscovery.IsCharging(status));
    }

    [Fact]
    public void Empty_host_means_mqtt_is_disabled()
    {
        Assert.False(new MqttOptions().IsConfigured);
        Assert.True(new MqttOptions { Host = "broker" }.IsConfigured);
    }
}
