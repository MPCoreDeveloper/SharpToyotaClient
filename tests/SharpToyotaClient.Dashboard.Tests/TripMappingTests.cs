using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Trip mapping, identifier generation and CSV export.</summary>
public sealed class TripMappingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Keeps_units_and_derives_speed()
    {
        var response = new TripsResponseModel
        {
            payload = new TripsPayload
            {
                trips =
                [
                    new Trip
                    {
                        id = "trip-1",
                        summary = new TripSummary
                        {
                            startTs = "2026-12-24T08:12:00Z",
                            endTs = "2026-12-24T08:50:00Z",
                            length = 23_000,      // metres, as the live API reports it
                            duration = 2_280,     // seconds
                            maxSpeed = 82,
                            startLat = 52.09,
                            startLon = 5.12,
                            endLat = 52.22,
                            endLon = 4.95,
                        },
                        route =
                        [
                            new TripRoute { lat = 52.09, lon = 5.12 },
                            new TripRoute { lat = 52.15, lon = 5.05 },
                        ],
                    },
                ],
            },
        };

        var trips = TripMapper.Map("VIN1", response, Now);

        var trip = Assert.Single(trips);
        Assert.Equal("trip-1", trip.TripId);
        Assert.Equal(23, trip.DistanceKm);
        Assert.Equal(38, trip.DurationMinutes);
        Assert.Equal(36.3, trip.AvgSpeedKmh!.Value, 1);
        Assert.Equal(82, trip.MaxSpeedKmh);
        Assert.NotNull(trip.RouteJson);
        Assert.Equal(Now, trip.SyncedUtc);
    }

    [Fact]
    public void Skips_trips_without_a_start_timestamp_and_builds_fallback_ids()
    {
        var response = new TripsResponseModel
        {
            payload = new TripsPayload
            {
                trips =
                [
                    new Trip { id = "no-timestamp", summary = new TripSummary { length = 5 } },
                    new Trip { summary = new TripSummary { startTs = "2026-12-25T07:00:00Z", length = 5, duration = 10 } },
                ],
            },
        };

        var trips = TripMapper.Map("VIN1", response, Now);

        var trip = Assert.Single(trips);
        Assert.StartsWith("VIN1-", trip.TripId, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_or_missing_payloads_yield_no_trips()
    {
        Assert.Empty(TripMapper.Map("VIN1", null, Now));
        Assert.Empty(TripMapper.Map("VIN1", new TripsResponseModel { payload = new TripsPayload() }, Now));
    }

    [Fact]
    public void SnapshotId_is_sortable_and_26_characters()
    {
        var early = SnapshotId.New(Now);
        var late = SnapshotId.New(Now.AddMinutes(1));

        Assert.Equal(26, early.Length);
        Assert.Equal(26, late.Length);
        Assert.True(string.CompareOrdinal(early, late) < 0);
        Assert.NotEqual(early, SnapshotId.New(Now));
    }

    [Fact]
    public void WeekStart_returns_monday()
    {
        var thursday = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 12, 21), TripRepository.WeekStart(thursday));
    }

    [Fact]
    public void Csv_export_contains_header_and_one_row_per_trip()
    {
        var trips = new List<TripRecord>
        {
            new()
            {
                TripId = "trip,1",
                Vin = "VIN1",
                StartedUtc = Now,
                EndedUtc = Now.AddMinutes(30),
                DistanceKm = 12.5,
                DurationMinutes = 30,
                AvgSpeedKmh = 25,
                MaxSpeedKmh = 60,
                EnergyKwh = 2.4,
                StartLat = 52.09,
                StartLon = 5.12,
                SyncedUtc = Now,
            },
        };

        var csv = CsvExporter.ToCsv(trips);
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.Equal(CsvExporter.Header, lines[0]);
        Assert.StartsWith("\"trip,1\",", lines[1], StringComparison.Ordinal);
        Assert.Contains("12.5", lines[1], StringComparison.Ordinal);
        Assert.Contains("2.4", lines[1], StringComparison.Ordinal);
        Assert.Contains("19.2", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Converts_the_live_camelCase_units_to_kilometres_and_minutes()
    {
        // GET /v1/trips on a bZ4X: length 9412 (metres), duration 703 (seconds), averageSpeed 48.2 km/h.
        var response = new TripsResponseModel
        {
            payload = new TripsPayload
            {
                trips =
                [
                    new Trip
                    {
                        id = "live-trip",
                        summary = new TripSummary
                        {
                            startTs = "2026-12-24T23:28:09Z",
                            length = 9_412,
                            duration = 703,
                            averageSpeed = 48.2,
                        },
                    },
                ],
            },
        };

        var trip = Assert.Single(TripMapper.Map("VIN1", response, Now));

        Assert.Equal(9.4, trip.DistanceKm, 1);
        Assert.Equal(12, trip.DurationMinutes);
        Assert.Equal(48.2, trip.AvgSpeedKmh!.Value, 1);
    }

    [Fact]
    public void Nickname_equal_to_the_vin_falls_back_to_the_model()
    {
        var unnamed = new VehicleRecord("VIN1", "VIN1", "D-SUV EV", 2022, true, true, true, Now, Now);
        var named = new VehicleRecord("VIN1", "My car", "D-SUV EV", 2022, true, true, true, Now, Now);

        Assert.Equal("D-SUV EV", unnamed.DisplayName);
        Assert.Equal("My car", named.DisplayName);
    }

    [Fact]
    public void Csv_export_of_no_trips_is_header_only()
    {
        var csv = CsvExporter.ToCsv([]);

        Assert.Equal(CsvExporter.Header, csv.Trim());
    }
}
