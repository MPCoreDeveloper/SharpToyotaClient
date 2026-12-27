using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Repository tests against a real, temporary SharpCoreDB file.</summary>
public sealed class RepositoryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Vehicles_upsert_preserves_first_seen_and_updates_last_seen()
    {
        await using var db = new TestDatabase();
        var vehicle = new VehicleRecord("VIN1", "Old name", "Yaris", 2024, true, true, true, Start, Start);

        await db.Vehicles.UpsertAsync(vehicle);
        await db.Vehicles.UpsertAsync(vehicle with
        {
            Nickname = "New name",
            LastSeenUtc = Start.AddHours(2),
            FirstSeenUtc = Start.AddHours(2),
        });

        var stored = await db.Vehicles.GetAsync("VIN1");

        Assert.NotNull(stored);
        Assert.Equal("New name", stored!.Nickname);
        Assert.Equal(Start, stored.FirstSeenUtc);
        Assert.Equal(Start.AddHours(2), stored.LastSeenUtc);
        Assert.Equal(1, await db.Vehicles.CountAsync());
    }

    [Fact]
    public async Task Snapshots_return_the_newest_per_vehicle_and_prune_old_rows()
    {
        await using var db = new TestDatabase();

        await db.Vehicles.UpsertAsync(new VehicleRecord("VIN1", "One", null, null, true, false, false, Start, Start));
        await db.Vehicles.UpsertAsync(new VehicleRecord("VIN2", "Two", null, null, true, false, false, Start, Start));

        await db.Snapshots.AddAsync(TestDatabase.Snapshot(captured: Start, battery: 50));
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(captured: Start.AddHours(1), battery: 60));
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(vin: "VIN2", captured: Start.AddHours(2), battery: 70));

        var latest = await db.Snapshots.GetLatestAsync("VIN1");
        Assert.NotNull(latest);
        Assert.Equal(60, latest!.BatteryLevel);
        Assert.Equal(Start.AddHours(1), latest.CapturedUtc);

        var all = await db.Snapshots.GetLatestForAllAsync();
        Assert.Equal(2, all.Count);
        Assert.Equal(70, all["VIN2"].BatteryLevel);

        var pruned = await db.Snapshots.PruneAsync(Start.AddMinutes(30));
        Assert.Equal(1, pruned);
        Assert.Equal(2, await db.Snapshots.CountAsync());
    }

    [Fact]
    public async Task Snapshots_keep_nulls_as_nulls()
    {
        await using var db = new TestDatabase();
        await db.Snapshots.AddAsync(new SnapshotRecord
        {
            Id = SnapshotId.New(Start),
            Vin = "VIN1",
            CapturedUtc = Start,
            StoredUtc = Start,
            Source = "sync",
            BatteryLevel = null,
            OdometerKm = 1234.5,
            OpenDoors = ["driver"],
            Locked = null,
        });

        var stored = await db.Snapshots.GetLatestAsync("VIN1");

        Assert.NotNull(stored);
        Assert.Null(stored!.BatteryLevel);
        Assert.Null(stored.Locked);
        Assert.Equal(1234.5, stored.OdometerKm);
        Assert.Equal(["driver"], stored.OpenDoors);
        Assert.True(stored.HasData);
    }

    [Fact]
    public async Task Snapshot_history_respects_the_from_filter()
    {
        await using var db = new TestDatabase();
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(captured: Start));
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(captured: Start.AddDays(2)));

        var history = await db.Snapshots.GetHistoryAsync("VIN1", Start.AddDays(1));

        Assert.Single(history);
        Assert.Equal(Start.AddDays(2), history[0].CapturedUtc);
    }

    [Fact]
    public async Task Trip_upserts_are_idempotent_and_weekly_stats_aggregate()
    {
        await using var db = new TestDatabase();

        var trip = new TripRecord
        {
            TripId = "trip-1",
            Vin = "VIN1",
            StartedUtc = Start,
            EndedUtc = Start.AddMinutes(30),
            DistanceKm = 20,
            DurationMinutes = 30,
            SyncedUtc = Start,
        };

        await db.Trips.UpsertManyAsync("VIN1", [trip]);
        await db.Trips.UpsertManyAsync("VIN1", [trip with { DistanceKm = 25 }]);

        Assert.Equal(1, await db.Trips.CountAsync("VIN1"));

        var stored = await db.Trips.QueryAsync("VIN1", Start.AddDays(-1), Start.AddDays(1));
        Assert.Single(stored);
        Assert.Equal(25, stored[0].DistanceKm);

        var weekly = await db.Trips.GetWeeklyStatsAsync("VIN1", Start.AddDays(-7), Start.AddDays(7));
        var week = Assert.Single(weekly);
        Assert.Equal(new DateOnly(2026, 12, 14), week.WeekStart);
        Assert.Equal(25, week.Totals.DistanceKm);
        Assert.Equal(1, week.Totals.TripCount);
    }

    [Fact]
    public async Task Sync_runs_are_recorded_and_queryable()
    {
        await using var db = new TestDatabase();

        await db.SyncRuns.AddAsync(new SyncRunRecord(
            SnapshotId.New(Start), "scheduler", null, Start, Start.AddMinutes(1), "success", null));
        await db.SyncRuns.AddAsync(new SyncRunRecord(
            SnapshotId.New(Start.AddMinutes(5)), "command", "VIN1", Start.AddMinutes(5), Start.AddMinutes(6), "failed", "boom"));

        var recent = await db.SyncRuns.GetRecentAsync(10);
        Assert.Equal(2, recent.Count);
        Assert.Equal("command", recent[0].Kind);

        var last = await db.SyncRuns.GetLastAsync("scheduler");
        Assert.NotNull(last);
        Assert.Equal("success", last!.Outcome);
    }

    [Fact]
    public async Task Settings_round_trip_values_and_dates()
    {
        await using var db = new TestDatabase();

        await db.Settings.SetAsync(SettingKeys.LastTripSyncUtc, Start.ToDb());
        await db.Settings.SetAsync(SettingKeys.PollIntervalMinutes, "15");

        Assert.Equal("15", await db.Settings.GetAsync(SettingKeys.PollIntervalMinutes));
        Assert.Equal(Start, await db.Settings.GetDateAsync(SettingKeys.LastTripSyncUtc));
        Assert.Null(await db.Settings.GetAsync("missing"));

        var all = await db.Settings.GetAllAsync();
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public async Task Analytics_builds_a_report_from_stored_rows()
    {
        await using var db = new TestDatabase();

        await db.Vehicles.UpsertAsync(new VehicleRecord("VIN1", "Test car", "EV", 2024, true, true, true, Start, Start));
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(captured: Start.AddHours(-2), battery: 30) with
        {
            ChargingStatus = "CHARGING",
        });
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(captured: Start.AddHours(-1), battery: 55) with
        {
            ChargingStatus = "NOT_CHARGING",
        });
        await db.Trips.UpsertManyAsync("VIN1",
        [
            new TripRecord
            {
                TripId = "trip-1",
                Vin = "VIN1",
                StartedUtc = Start.AddDays(-1),
                EndedUtc = Start.AddDays(-1).AddMinutes(30),
                DistanceKm = 20,
                DurationMinutes = 30,
                SyncedUtc = Start,
            },
        ]);

        var report = await db.Analytics.BuildReportAsync("VIN1", 30);

        Assert.Equal("VIN1", report.Vin);
        Assert.Single(report.Sessions);
        Assert.Equal(16, report.Sessions[0].BatteryKwh, 1);

        var trips = await db.Analytics.GetTripsWithEnergyAsync("VIN1", Start.AddDays(-2), Start.AddDays(1), 500);
        Assert.Single(trips);

        var curve = await db.Analytics.GetSessionCurveAsync(report.Sessions[0].Id);
        Assert.Contains(curve, point => point.PowerKw is > 0);
    }

    [Fact]
    public async Task Model_profile_supplies_defaults_until_the_owner_overrides_them()
    {
        await using var db = new TestDatabase();

        await db.Vehicles.UpsertAsync(new VehicleRecord("VIN1", "My car", "bZ4X", 2024, true, true, true, Start, Start));

        var defaults = await db.EvSettings.GetAsync("VIN1");
        Assert.Equal(64, defaults.BatteryCapacityKwh, 1);
        Assert.Equal(18, defaults.ReferenceKwhPer100Km!.Value, 1);
        Assert.Equal(11, defaults.MaxAcPowerKw!.Value, 1);
        Assert.Equal(150, defaults.MaxDcPowerKw!.Value, 1);
        Assert.Equal("Toyota bZ4X", defaults.ProfileName);

        await db.Settings.SetAsync(EvSettingsProvider.CapacityKey("VIN1"), "73.1");

        var overridden = await db.EvSettings.GetAsync("VIN1");
        Assert.Equal(73.1, overridden.BatteryCapacityKwh, 1);
        Assert.Equal("Toyota bZ4X", overridden.ProfileName);
    }

    [Fact]
    public async Task Energy_rows_round_trip_and_overrides_survive_recomputation()
    {
        await using var db = new TestDatabase();

        var session = new ChargingSessionRecord
        {
            Id = "S1",
            Vin = "VIN1",
            StartedUtc = Start,
            EndedUtc = Start.AddHours(2),
            StartSoc = 30,
            EndSoc = 60,
            DurationMinutes = 120,
            BatteryKwh = 19.2,
            MeteredKwh = 21.8,
            MeterSource = "estimated",
            LossKwh = 2.6,
            EfficiencyPercent = 88.1,
            AvgPowerKw = 9.6,
            PeakPowerKw = 10.8,
            PowerType = "ac",
            Cost = 6.54,
            PricePerKwh = 0.30,
            IsComplete = true,
            UpdatedUtc = Start,
        };

        await db.Energy.ReplaceSessionsAsync("VIN1", Start.AddDays(-1), [session]);

        var stored = await db.Energy.GetSessionsAsync("VIN1", Start.AddDays(-1), Start.AddDays(1));
        var only = Assert.Single(stored);
        Assert.Equal(19.2, only.BatteryKwh, 2);
        Assert.Equal("estimated", only.MeterSource);
        Assert.True(only.IsComplete);

        await db.Energy.SetSessionOverrideAsync("S1", "VIN1", 22.5);
        var overrides = await db.Energy.GetSessionOverridesAsync();
        Assert.Equal(22.5, overrides["S1"], 2);

        await db.Energy.UpsertTripEnergyAsync(
        [
            new TripEnergyRecord("trip-1", "VIN1", Start, 20, 3.6, 18, 80, 74, "soc", Start),
        ]);

        var tripEnergy = await db.Energy.GetTripEnergyAsync("VIN1", Start.AddDays(-1), Start.AddDays(1));
        Assert.Equal(18, Assert.Single(tripEnergy).KwhPer100Km!.Value, 1);

        await db.Energy.AddMeterReadingAsync(new MeterReadingRecord("M1", "VIN1", "charger", 100, Start));
        await db.Energy.AddMeterReadingAsync(new MeterReadingRecord("M2", "VIN1", "charger", 121.8, Start.AddHours(2)));
        var readings = await db.Energy.GetMeterReadingsAsync("VIN1", Start.AddDays(-1), Start.AddDays(1));
        Assert.Equal(2, readings.Count);
        Assert.Equal(100, readings[0].Kwh, 1);

        await db.Energy.AddAmbientTemperatureAsync(new AmbientTemperatureRecord("T1", "VIN1", 7.5, Start));
        Assert.Equal(7.5, Assert.Single(await db.Energy.GetAmbientTemperaturesAsync("VIN1", Start.AddDays(-1), Start.AddDays(1))).TempC, 1);
    }
}
