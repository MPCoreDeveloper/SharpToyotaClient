using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// The EV energy engine: charging-session detection, measured vs estimated losses, trip energy and the
/// energy budget. Pure functions, no database or network.
/// </summary>
public sealed class EvEnergyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static readonly EvParameters Parameters = new(
        BatteryCapacityKwh: 60,
        PricePerKwh: 0.30,
        AcEfficiencyPercent: 90,
        DcEfficiencyPercent: 95);

    [Fact]
    public void Detects_a_session_and_estimates_the_loss()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-2), 40, "NOT_CHARGING"),
            Snap(Now.AddHours(-2), 40, "CHARGING"),
            Snap(Now.AddMinutes(-90), 50, "CHARGING"),
            Snap(Now.AddHours(-1), 60, "NOT_CHARGING"),
        };

        var session = Assert.Single(EvEnergy.DetectSessions("VIN1", snapshots, Parameters, now: Now));

        Assert.Equal(40, session.StartSoc);
        Assert.Equal(60, session.EndSoc);
        Assert.Equal(12, session.BatteryKwh, 2);
        Assert.Equal(60, session.DurationMinutes);
        Assert.Equal("estimated", session.MeterSource);
        Assert.Equal(13.33, session.MeteredKwh!.Value, 2);
        Assert.Equal(1.33, session.LossKwh!.Value, 2);
        Assert.Equal(10, session.LossPercent!.Value, 1);
        Assert.Equal("ac", session.PowerType);
        Assert.True(session.IsComplete);
        Assert.Equal(12, session.AvgPowerKw!.Value, 2);
    }

    [Fact]
    public void Measured_meter_readings_replace_the_estimate()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-2), 40, "CHARGING"),
            Snap(Now.AddHours(-1), 60, "NOT_CHARGING"),
        };

        var readings = new[]
        {
            new MeterReadingRecord("M1", "VIN1", "charger", 100, Now.AddHours(-2).AddMinutes(-1)),
            new MeterReadingRecord("M2", "VIN1", "charger", 113.4, Now.AddHours(-1).AddMinutes(1)),
        };

        var session = Assert.Single(EvEnergy.DetectSessions("VIN1", snapshots, Parameters, readings, now: Now));

        Assert.Equal("meter", session.MeterSource);
        Assert.Equal(13.4, session.MeteredKwh!.Value, 2);
        Assert.Equal(1.4, session.LossKwh!.Value, 2);
        Assert.Equal(89.6, session.EfficiencyPercent!.Value, 1);
    }

    [Fact]
    public void A_manual_override_wins_over_the_counter()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-2), 40, "CHARGING"),
            Snap(Now.AddHours(-1), 60, "NOT_CHARGING"),
        };

        var id = EvEnergy.SessionId("VIN1", Now.AddHours(-2));
        var overrides = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { [id] = 12.6 };

        var session = Assert.Single(EvEnergy.DetectSessions("VIN1", snapshots, Parameters, null, overrides, Now));

        Assert.Equal("manual", session.MeterSource);
        Assert.Equal(12.6, session.MeteredKwh!.Value, 2);
        Assert.Equal(0.6, session.LossKwh!.Value, 2);
    }

    [Fact]
    public void High_power_is_classified_as_dc()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-1), 30, "CHARGING"),
            Snap(Now.AddMinutes(-50), 40, "CHARGING"),
            Snap(Now.AddMinutes(-40), 42, "NOT_CHARGING"),
        };

        var session = Assert.Single(EvEnergy.DetectSessions("VIN1", snapshots, Parameters, now: Now));

        Assert.Equal("dc", session.PowerType);
        Assert.Equal(36, session.PeakPowerKw!.Value, 1);
        Assert.Equal(7.2 / 0.95, session.MeteredKwh!.Value, 2);
    }

    [Fact]
    public void A_session_starts_at_the_first_snapshot_with_a_state_of_charge()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-2), null, "CHARGING"),
            Snap(Now.AddMinutes(-90), 40, "CHARGING"),
            Snap(Now.AddHours(-1), 60, "NOT_CHARGING"),
        };

        var session = Assert.Single(EvEnergy.DetectSessions("VIN1", snapshots, Parameters, now: Now));

        Assert.Equal(40, session.StartSoc);
        Assert.Equal(60, session.EndSoc);
        Assert.Equal(12, session.BatteryKwh, 2);
    }

    [Fact]
    public void A_running_session_has_no_end_time()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-1), 40, "CHARGING"),
            Snap(Now.AddMinutes(-30), 50, "CHARGING"),
        };

        var session = Assert.Single(EvEnergy.DetectSessions("VIN1", snapshots, Parameters, now: Now));

        Assert.Null(session.EndedUtc);
        Assert.False(session.IsComplete);
        Assert.Equal(6, session.BatteryKwh, 2);

        var summary = EvEnergy.Summarise([session], [], new EnergyBudget(0, 0, 0, 0), null, Now);
        Assert.True(summary.LastSessionIsOpen);
    }

    [Theory]
    [InlineData("CHARGING", true)]
    [InlineData("charging", true)]
    [InlineData("NOT_CHARGING", false)]
    [InlineData("CHARGE_COMPLETE", false)]
    [InlineData(null, false)]
    public void Charging_status_parsing_is_shared_with_home_assistant(string? status, bool expected)
    {
        Assert.Equal(expected, EvEnergy.IsCharging(status));
    }

    private static SnapshotRecord Snap(
        DateTimeOffset at,
        int? soc,
        string? charging = null,
        double? odometerKm = null,
        bool? climateOn = null) => new()
        {
            Id = SnapshotId.New(at),
            Vin = "VIN1",
            CapturedUtc = at,
            StoredUtc = at,
            Source = "sync",
            BatteryLevel = soc,
            ChargingStatus = charging,
            OdometerKm = odometerKm,
            ClimateOn = climateOn,
        };
}
