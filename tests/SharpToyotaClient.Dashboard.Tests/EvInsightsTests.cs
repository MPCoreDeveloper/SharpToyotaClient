using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Trip energy attribution, the energy budget and the efficiency breakdowns.</summary>
public sealed class EvInsightsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static readonly EvParameters Parameters = new(60, 0.30, 90, 95);

    [Fact]
    public void Trip_energy_uses_the_state_of_charge_drop()
    {
        var trip = Trip("trip-1", Now.AddHours(-2), distanceKm: 20, durationMinutes: 60, avgSpeedKmh: 20);
        var snapshots = new[]
        {
            Snap(Now.AddHours(-2).AddMinutes(-5), 80),
            Snap(Now.AddHours(-1).AddMinutes(5), 74),
        };

        var energy = Assert.Single(EvEnergy.EstimateTripEnergy("VIN1", [trip], snapshots, Parameters, now: Now));

        Assert.Equal("soc", energy.Method);
        Assert.Equal(3.6, energy.EnergyKwh, 2);
        Assert.Equal(18, energy.KwhPer100Km!.Value, 1);
        Assert.Equal(80, energy.StartSoc);
        Assert.Equal(74, energy.EndSoc);
    }

    [Fact]
    public void Trip_energy_falls_back_to_the_distance_when_snapshots_are_missing()
    {
        var trip = Trip("trip-1", Now.AddHours(-2), distanceKm: 20, durationMinutes: 60, avgSpeedKmh: 20);

        var energy = Assert.Single(EvEnergy.EstimateTripEnergy("VIN1", [trip], [], Parameters, now: Now));

        Assert.Equal("estimate", energy.Method);
        Assert.Equal(3.6, energy.EnergyKwh, 2);
        Assert.Equal(18, energy.KwhPer100Km!.Value, 1);
    }

    [Fact]
    public void Budget_splits_driving_climate_standby_and_charging_loss()
    {
        var snapshots = new[]
        {
            Snap(Now.AddHours(-4), 80, odometerKm: 1000),
            Snap(Now.AddHours(-3), 78, odometerKm: 1000),
            Snap(Now.AddHours(-2), 77, odometerKm: 1000, climateOn: true),
            Snap(Now.AddHours(-1), 75, odometerKm: 1020),
        };

        var trips = new[]
        {
            new TripEnergyRecord("trip-1", "VIN1", Now.AddHours(-1), 20, 2.0, 10, 77, 75, "soc", Now),
        };

        var sessions = new[] { Session(lossKwh: 0.5) };

        var budget = EvEnergy.BuildBudget(snapshots, trips, Parameters.BatteryCapacityKwh, sessions);

        Assert.Equal(2.0, budget.DrivingKwh, 2);
        Assert.Equal(0.6, budget.ClimateKwh, 2);
        Assert.Equal(1.2, budget.StandbyKwh, 2);
        Assert.Equal(0.5, budget.ChargingLossKwh, 2);
        Assert.Equal(4.3, budget.TotalKwh, 2);
    }

    [Fact]
    public void Temperature_buckets_use_the_nearest_reading()
    {
        var trips = new[]
        {
            Trip("trip-1", Now.AddHours(-2), 10, 30, 20),
            Trip("trip-2", Now.AddHours(-1), 10, 30, 20),
        };

        var energy = new[]
        {
            new TripEnergyRecord("trip-1", "VIN1", Now.AddHours(-2), 10, 2.0, 20, 80, 76, "soc", Now),
            new TripEnergyRecord("trip-2", "VIN1", Now.AddHours(-1), 10, 3.0, 30, 76, 71, "soc", Now),
        };

        var temperatures = new[]
        {
            new AmbientTemperatureRecord("T1", "VIN1", 5, Now.AddHours(-2)),
            new AmbientTemperatureRecord("T2", "VIN1", 25, Now.AddHours(-1)),
        };

        var buckets = EvEnergy.ByTemperature(trips, energy, temperatures);

        Assert.Equal(20, buckets.Single(bucket => bucket.Label == "0–10 °C").KwhPer100Km!.Value, 1);
        Assert.Equal(30, buckets.Single(bucket => bucket.Label == "20–30 °C").KwhPer100Km!.Value, 1);
    }

    [Fact]
    public void Speed_buckets_group_by_average_speed()
    {
        var trips = new[]
        {
            Trip("trip-1", Now.AddHours(-2), 10, 30, 40),
            Trip("trip-2", Now.AddHours(-1), 10, 30, 120),
        };

        var energy = new[]
        {
            new TripEnergyRecord("trip-1", "VIN1", Now.AddHours(-2), 10, 2.0, 20, 80, 76, "soc", Now),
            new TripEnergyRecord("trip-2", "VIN1", Now.AddHours(-1), 10, 3.0, 30, 76, 71, "soc", Now),
        };

        var buckets = EvEnergy.BySpeed(trips, energy);

        Assert.Equal(20, buckets.Single(bucket => bucket.Label == "30–50 km/h").KwhPer100Km!.Value, 1);
        Assert.Equal(30, buckets.Single(bucket => bucket.Label == "≥ 110 km/h").KwhPer100Km!.Value, 1);
    }

    [Fact]
    public void Full_range_is_the_median_of_scaled_range_samples()
    {
        var snapshots = new[]
        {
            Snap(Now.AddDays(-1), 50, evRangeKm: 210),
            Snap(Now.AddDays(-2), 60, evRangeKm: 252),
            Snap(Now.AddDays(-3), 70, evRangeKm: 294),
        };

        Assert.Equal(420, EvEnergy.EstimateFullRangeKm(snapshots, Now));
    }

    [Fact]
    public void Summary_aggregates_sessions_and_trips()
    {
        var sessions = new[] { Session(batteryKwh: 10, meteredKwh: 11, lossKwh: 1, cost: 3.3, lossPercent: 9.1) };
        var trips = new[]
        {
            new TripEnergyRecord("trip-1", "VIN1", Now.AddDays(-1), 50, 8.0, 16, 80, 68, "soc", Now),
        };
        var budget = new EnergyBudget(8, 1, 2, 1);

        var summary = EvEnergy.Summarise(sessions, trips, budget, 400, Now);

        Assert.Equal(10, summary.ChargedKwh, 2);
        Assert.Equal(11, summary.MeteredKwh, 2);
        Assert.Equal(9.1, summary.LossPercent, 1);
        Assert.Equal(50, summary.DistanceKm, 1);
        Assert.Equal(16, summary.KwhPer100Km, 1);
        Assert.Equal(3.3, summary.Cost, 2);
        Assert.Equal(6.6, summary.CostPer100Km, 2);
        Assert.Equal(10, summary.LastSessionKwh);
        Assert.Equal(400, summary.EstimatedFullRangeKm);
    }

    [Fact]
    public void The_bZ4X_profile_matches_toyota_model_descriptions()
    {
        Assert.Equal("bz4x", VehicleProfile.ForModel("bZ4X")!.Key);
        Assert.Equal("bz4x", VehicleProfile.ForModel("Toyota bZ4X AWD")!.Key);
        Assert.Equal("bz4x", VehicleProfile.ForModel("D-SUV EV")!.Key);
        Assert.Equal(64, VehicleProfile.ForModel("bZ4X")!.UsableBatteryKwh, 1);
        Assert.Equal(18.3, VehicleProfile.ForModel("bZ4X")!.ReferenceKwhPer100Km, 1);
        Assert.Null(VehicleProfile.ForModel("Yaris Cross"));
    }

    [Fact]
    public void Specific_models_are_not_classified_as_a_plain_bZ4X()
    {
        Assert.Equal("bz4x-touring", VehicleProfile.ForModel("Toyota bZ4X Touring")!.Key);
        Assert.Equal("bz4x-touring", VehicleProfile.ForModel("bZ Touring")!.Key);
        Assert.Equal("chrplus", VehicleProfile.ForModel("Toyota C-HR+")!.Key);
        Assert.Equal("chrplus", VehicleProfile.ForModel("C-HR Plus")!.Key);
    }

    [Fact]
    public void A_known_model_year_selects_the_facelift_battery()
    {
        Assert.Equal("bz4x", VehicleProfile.ForModel("bZ4X", 2024)!.Key);
        Assert.Equal("bz4x-2025-731-11", VehicleProfile.ForModel("bZ4X", 2025)!.Key);
        Assert.Equal("bz4x-2025-731-11", VehicleProfile.ForModel("D-SUV EV", 2026)!.Key);
        Assert.Equal("bz4x-touring", VehicleProfile.ForModel("bZ4X Touring", 2026)!.Key);
        Assert.Equal(69, VehicleProfile.ForModel("bZ4X", 2025)!.UsableBatteryKwh, 1);
    }

    [Fact]
    public void The_launch_edition_preset_carries_the_owner_calibration()
    {
        var profile = VehicleProfile.ForKey("bz4x-2022-launch-edition");

        Assert.NotNull(profile);
        Assert.Equal(64, profile!.UsableBatteryKwh, 1);
        Assert.Equal(71.4, profile.GrossBatteryKwh, 1);
        Assert.Equal(19.4, profile.ReferenceKwhPer100Km, 1);
        Assert.Equal(6.6, profile.MaxAcPowerKw, 1);
        Assert.Equal(1, profile.AcPhases!.Value);
        Assert.Contains("20", profile.DisplayName, StringComparison.Ordinal);
        Assert.Contains("glass roof", profile.DisplayName, StringComparison.Ordinal);
        Assert.Contains("19.4", profile.Notes!, StringComparison.Ordinal);

        var threePhase = VehicleProfile.ForKey("bz4x-2022-launch-edition-3phase")!;
        Assert.Equal(19.4, threePhase.ReferenceKwhPer100Km, 1);
        Assert.Equal(11, threePhase.MaxAcPowerKw, 1);
        Assert.Equal(3, threePhase.AcPhases!.Value);
    }

    [Fact]
    public void Presets_cover_the_facelift_batteries_chrplus_and_77_kwh_variant()
    {
        Assert.Equal(54, VehicleProfile.ForKey("bz4x-2025-577")!.UsableBatteryKwh, 1);
        Assert.Equal(57.7, VehicleProfile.ForKey("bz4x-2025-577")!.GrossBatteryKwh, 1);
        Assert.Equal(69, VehicleProfile.ForKey("bz4x-2025-731-22")!.UsableBatteryKwh, 1);
        Assert.Equal(22, VehicleProfile.ForKey("bz4x-2025-731-22")!.MaxAcPowerKw, 1);

        var chrPlus77 = VehicleProfile.ForKey("chrplus-77-22")!;
        Assert.Equal(72, chrPlus77.UsableBatteryKwh, 1);
        Assert.Equal(77, chrPlus77.GrossBatteryKwh, 1);
        Assert.Equal(22, chrPlus77.MaxAcPowerKw, 1);
        Assert.Equal(72, VehicleProfile.ForKey("chrplus-77-awd-22")!.UsableBatteryKwh, 1);

        Assert.Equal("chrplus-77-22", VehicleProfile.ForKey("CHRPLUS-77-22")!.Key);
        Assert.Null(VehicleProfile.ForKey("does-not-exist"));
    }

    [Fact]
    public void Every_preset_has_a_unique_key_and_physically_sane_values()
    {
        Assert.Equal(
            VehicleProfile.Known.Count,
            VehicleProfile.Known.Select(profile => profile.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        Assert.All(VehicleProfile.Known, profile =>
        {
            Assert.InRange(profile.UsableBatteryKwh, 5, 250);
            Assert.InRange(profile.GrossBatteryKwh, profile.UsableBatteryKwh, 250);
            Assert.InRange(profile.ReferenceKwhPer100Km, 5, 60);
            Assert.InRange(profile.MaxAcPowerKw, 1, 100);
            Assert.InRange(profile.MaxDcPowerKw, 1, 500);
            Assert.True(profile.AcPhases is 1 or 3, $"{profile.Key} has no 1/3-phase value");
            Assert.False(string.IsNullOrWhiteSpace(profile.Notes), $"{profile.Key} has no notes");
        });
    }

    [Fact]
    public void Power_curve_computes_the_power_between_snapshots()
    {
        var snapshots = new[]
        {
            Snap(Now.AddMinutes(-20), 30),
            Snap(Now.AddMinutes(-10), 40),
            Snap(Now, 42),
        };

        var curve = EvEnergy.BuildPowerCurve(snapshots, 60);

        Assert.Equal(3, curve.Count);
        Assert.Null(curve[0].PowerKw);
        Assert.Equal(36, curve[1].PowerKw!.Value, 1);
        Assert.Equal(7.2, curve[2].PowerKw!.Value, 1);
    }

    [Fact]
    public void Full_range_trend_groups_by_month()
    {
        var snapshots = new[]
        {
            Snap(Now.AddMonths(-1).AddDays(-2), 50, evRangeKm: 200),
            Snap(Now.AddMonths(-1).AddDays(-1), 50, evRangeKm: 205),
            Snap(Now.AddMonths(-1), 50, evRangeKm: 210),
            Snap(Now.AddDays(-3), 50, evRangeKm: 195),
            Snap(Now.AddDays(-2), 50, evRangeKm: 198),
            Snap(Now.AddDays(-1), 50, evRangeKm: 201),
        };

        var trend = EvEnergy.EstimateFullRangeTrend(snapshots, Now);

        Assert.Equal(2, trend.Count);
        Assert.Equal(410, trend[0].EstimatedFullRangeKm);
        Assert.Equal(396, trend[1].EstimatedFullRangeKm);
        Assert.Equal(3, trend[0].Samples);
    }

    private static SnapshotRecord Snap(
        DateTimeOffset at,
        int soc,
        double? odometerKm = null,
        bool? climateOn = null,
        double? evRangeKm = null) => new()
        {
            Id = SnapshotId.New(at),
            Vin = "VIN1",
            CapturedUtc = at,
            StoredUtc = at,
            Source = "sync",
            BatteryLevel = soc,
            OdometerKm = odometerKm,
            ClimateOn = climateOn,
            EvRangeKm = evRangeKm,
        };

    private static TripRecord Trip(
        string id,
        DateTimeOffset started,
        double distanceKm,
        int durationMinutes,
        double avgSpeedKmh) => new()
        {
            TripId = id,
            Vin = "VIN1",
            StartedUtc = started,
            EndedUtc = started.AddMinutes(durationMinutes),
            DistanceKm = distanceKm,
            DurationMinutes = durationMinutes,
            AvgSpeedKmh = avgSpeedKmh,
            SyncedUtc = Now,
        };

    private static ChargingSessionRecord Session(
        double batteryKwh = 8,
        double meteredKwh = 9,
        double lossKwh = 1,
        double cost = 2.7,
        double lossPercent = 11.1) => new()
        {
            Id = "S1",
            Vin = "VIN1",
            StartedUtc = Now.AddDays(-1),
            EndedUtc = Now.AddDays(-1).AddHours(1),
            StartSoc = 30,
            EndSoc = 43,
            DurationMinutes = 60,
            BatteryKwh = batteryKwh,
            MeteredKwh = meteredKwh,
            MeterSource = "estimated",
            LossKwh = lossKwh,
            EfficiencyPercent = 100 - lossPercent,
            AvgPowerKw = 8,
            PowerType = "ac",
            Cost = cost,
            PricePerKwh = 0.30,
            IsComplete = true,
            UpdatedUtc = Now,
        };
}
