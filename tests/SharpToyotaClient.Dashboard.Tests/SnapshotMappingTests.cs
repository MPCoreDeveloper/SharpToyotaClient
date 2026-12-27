using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Snapshot mapping and unit handling; pure, no database or network.</summary>
public sealed class SnapshotMappingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Reads_ranges_that_system_text_json_returns_as_json_elements()
    {
        // The live bZ4X payload: {"evRange":{"unit":"km","value":287.7}} — RangeValue.value is object,
        // so System.Text.Json hands over a JsonElement, not a double.
        using var electricJson = System.Text.Json.JsonDocument.Parse(
            """{"payload":{"batteryLevel":76,"chargingStatus":"none","evRange":{"unit":"km","value":287.7},"lastUpdateTimestamp":"2026-12-27T09:50:21Z"}}""");
        using var telemetryJson = System.Text.Json.JsonDocument.Parse(
            """{"payload":{"odometer":{"value":30975,"unit":"km"},"distanceToEmpty":{"value":250,"unit":"km"}}}""");

        var electric = System.Text.Json.JsonSerializer.Deserialize<ElectricResponseModel>(electricJson.RootElement.GetRawText())!;
        var telemetry = System.Text.Json.JsonSerializer.Deserialize<TelemetryStatusResponseModel>(telemetryJson.RootElement.GetRawText())!;

        var snapshot = SnapshotMapper.Map("VIN1", electric, telemetry, null, null, null, now: Now);

        Assert.Equal(76, snapshot.BatteryLevel);
        Assert.Equal(287.7, snapshot.EvRangeKm!.Value, 1);
        Assert.Equal(30975, snapshot.OdometerKm!.Value, 1);
    }

    [Fact]
    public void Combines_every_response_into_one_snapshot()
    {
        var electric = new ElectricResponseModel
        {
            payload = new ElectricPayload
            {
                batteryLevel = 66,
                evRange = new RangeValue { value = "45", unit = "km" },
                chargingStatus = "CHARGING",
                remainingChargeTime = 95,
                lastUpdateTimestamp = "2026-12-27T09:00:00Z",
            },
        };

        var telemetry = new TelemetryStatusResponseModel
        {
            payload = new TelemetryPayload { odometer = new RangeValue { value = 12345, unit = "km" } },
        };

        var location = new LocationResponseModel
        {
            payload = new LocationPayload
            {
                vehicleLocation = new VehicleLocation { latitude = 52.0907, longitude = 5.1214, displayName = "Utrecht" },
            },
        };

        var status = new RemoteStatusResponseModel
        {
            payload = new VehicleStatusPayload
            {
                doors = new VehicleDoors
                {
                    driver = new DoorState
                    {
                        lockStatus = new ComponentState { status = "UNLOCKED" },
                        openStatus = new ComponentState { status = "OPEN" },
                    },
                    passenger = new DoorState { lockStatus = new ComponentState { status = "LOCKED" } },
                },
                windows = new VehicleWindows
                {
                    driver = new ComponentState { status = "OPEN" },
                    passenger = new ComponentState { status = "CLOSED" },
                },
            },
        };

        var climate = new ClimateStatusResponseModel
        {
            payload = new ClimateStatusPayload
            {
                status = "OFF",
                targetTemperature = new ClimateTemperature { value = 21.5 },
            },
        };

        var snapshot = SnapshotMapper.Map("VIN1", electric, telemetry, location, status, climate, "sync", Now);

        Assert.Equal("VIN1", snapshot.Vin);
        Assert.Equal(66, snapshot.BatteryLevel);
        Assert.Equal(45, snapshot.EvRangeKm);
        Assert.Equal(12345, snapshot.OdometerKm);
        Assert.Equal("CHARGING", snapshot.ChargingStatus);
        Assert.Equal(95, snapshot.MinutesToFull);
        Assert.False(snapshot.Locked);
        Assert.Equal(["driver"], snapshot.OpenDoors);
        Assert.Equal(["driver"], snapshot.OpenWindows);
        Assert.False(snapshot.ClimateOn);
        Assert.Equal(21.5, snapshot.ClimateTargetC);
        Assert.Equal("Utrecht", snapshot.LocationName);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero), snapshot.CapturedUtc);
        Assert.True(snapshot.HasData);
    }

    [Fact]
    public void Reports_locked_when_every_component_is_locked()
    {
        var status = new RemoteStatusResponseModel
        {
            payload = new VehicleStatusPayload
            {
                doors = new VehicleDoors
                {
                    driver = new DoorState { lockStatus = new ComponentState { status = "LOCKED" } },
                    passenger = new DoorState { lockStatus = new ComponentState { status = "LOCKED" } },
                },
            },
        };

        var snapshot = SnapshotMapper.Map("VIN1", null, null, null, status, null, "sync", Now);

        Assert.True(snapshot.Locked);
        Assert.Empty(snapshot.OpenDoors);
    }

    [Fact]
    public void Without_payloads_the_snapshot_has_no_data()
    {
        var snapshot = SnapshotMapper.Map("VIN1", null, null, null, null, null, "sync", Now);

        Assert.False(snapshot.HasData);
        Assert.Null(snapshot.BatteryLevel);
        Assert.Null(snapshot.Locked);
        Assert.Equal(Now, snapshot.StoredUtc);
    }

    [Theory]
    [InlineData(100d, "mi", 160.9344)]
    [InlineData(100d, "km", 100d)]
    [InlineData(1000d, "m", 1d)]
    [InlineData(100d, null, 100d)]
    public void Distances_are_normalised_to_kilometres(double value, string? unit, double expected)
    {
        var result = Units.ToKilometres(value, unit);

        Assert.NotNull(result);
        Assert.Equal(expected, result!.Value, 4);
    }

    [Fact]
    public void Durations_and_ages_are_human_readable()
    {
        Assert.Equal("42 min", Units.FormatDuration(42));
        Assert.Equal("1h 35m", Units.FormatDuration(95));
        Assert.Equal("just now", Units.FormatAge(Now.AddSeconds(-10), Now));
        Assert.Equal("5 min ago", Units.FormatAge(Now.AddMinutes(-5), Now));
        Assert.Equal("never", Units.FormatAge(null, Now));
    }
}
