namespace SharpToyotaClient.Dashboard.Data;

/// <summary>One row of the <c>vehicles</c> table.</summary>
/// <param name="Vin">Vehicle identification number (primary key).</param>
/// <param name="Nickname">Nickname configured in the MyToyota app.</param>
/// <param name="Model">Model description reported by Toyota.</param>
/// <param name="Year">Model year when reported.</param>
/// <param name="IsElectric">Whether the vehicle reports EV battery data.</param>
/// <param name="SupportsClimate">Whether remote climate control is advertised.</param>
/// <param name="SupportsRemoteLock">Whether remote locking is advertised.</param>
/// <param name="FirstSeenUtc">First successful sync.</param>
/// <param name="LastSeenUtc">Last successful sync.</param>
public sealed record VehicleRecord(
    string Vin,
    string? Nickname,
    string? Model,
    int? Year,
    bool IsElectric,
    bool SupportsClimate,
    bool SupportsRemoteLock,
    DateTimeOffset FirstSeenUtc,
    DateTimeOffset LastSeenUtc)
{
    /// <summary>Display name used throughout the UI.</summary>
    /// <remarks>
    /// Toyota returns the VIN as the nickname until the owner renames the car in the MyT app, so a
    /// nickname that equals the VIN falls back to the model description instead of repeating itself
    /// in the card title and subtitle.
    /// </remarks>
    public string DisplayName
    {
        get
        {
            var nickname = Nickname?.Trim();
            if (!string.IsNullOrEmpty(nickname) && !string.Equals(nickname, Vin, StringComparison.OrdinalIgnoreCase))
            {
                return nickname;
            }

            return string.IsNullOrWhiteSpace(Model) ? Vin : Model;
        }
    }
}

/// <summary>One row of the <c>vehicle_snapshots</c> table: a point-in-time observation.</summary>
public sealed record SnapshotRecord
{
    public required string Id { get; init; }
    public required string Vin { get; init; }
    public required DateTimeOffset CapturedUtc { get; init; }
    public required DateTimeOffset StoredUtc { get; init; }
    public required string Source { get; init; }

    public int? BatteryLevel { get; init; }
    public double? EvRangeKm { get; init; }
    public double? OdometerKm { get; init; }
    public string? ChargingStatus { get; init; }
    public int? MinutesToFull { get; init; }
    public bool? ClimateOn { get; init; }
    public double? ClimateTargetC { get; init; }
    public bool? Locked { get; init; }
    public IReadOnlyList<string> OpenDoors { get; init; } = [];
    public IReadOnlyList<string> OpenWindows { get; init; } = [];
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public string? LocationName { get; init; }
    public string? RawJson { get; init; }

    /// <summary>True when the snapshot carries at least one useful value.</summary>
    public bool HasData =>
        BatteryLevel is not null || EvRangeKm is not null ||
        OdometerKm is not null || Latitude is not null;
}

/// <summary>One row of the <c>trips</c> table.</summary>
public sealed record TripRecord
{
    public required string TripId { get; init; }
    public required string Vin { get; init; }
    public required DateTimeOffset StartedUtc { get; init; }
    public DateTimeOffset? EndedUtc { get; init; }
    public double DistanceKm { get; init; }
    public int DurationMinutes { get; init; }
    public double? AvgSpeedKmh { get; init; }
    public double? MaxSpeedKmh { get; init; }
    public double? StartLat { get; init; }
    public double? StartLon { get; init; }
    public double? EndLat { get; init; }
    public double? EndLon { get; init; }
    public string? RouteJson { get; init; }
    public DateTimeOffset SyncedUtc { get; init; }

    /// <summary>
    /// Energy used by the trip in kWh, joined from the <c>trip_energy</c> table when available.
    /// Not persisted on the trip row itself: Toyota does not report EV energy, so it is derived
    /// from the state-of-charge drop between snapshots (or estimated from the distance).
    /// </summary>
    public double? EnergyKwh { get; init; }

    /// <summary>Energy consumption in kWh per 100 km, derived from <see cref="EnergyKwh"/>.</summary>
    public double? KwhPer100Km =>
        EnergyKwh is > 0 && DistanceKm > 0
            ? Math.Round(EnergyKwh.Value / DistanceKm * 100, 1)
            : null;
}

/// <summary>One row of the <c>sync_runs</c> table: an audit record of a synchronisation attempt.</summary>
/// <param name="Id">Identifier of the run.</param>
/// <param name="Kind">status, trips or command.</param>
/// <param name="Vin">Vehicle the run applied to (null for account-wide runs).</param>
/// <param name="StartedUtc">Start of the run.</param>
/// <param name="FinishedUtc">End of the run.</param>
/// <param name="Outcome">success, failed or skipped.</param>
/// <param name="Message">Error summary (never contains credentials).</param>
public sealed record SyncRunRecord(
    string Id,
    string Kind,
    string? Vin,
    DateTimeOffset StartedUtc,
    DateTimeOffset? FinishedUtc,
    string Outcome,
    string? Message);

/// <summary>Result of one sync cycle, surfaced to the UI.</summary>
/// <param name="VehiclesSynced">Number of vehicles processed.</param>
/// <param name="SnapshotsStored">Number of snapshots written.</param>
/// <param name="TripsUpserted">Number of trips written or updated.</param>
/// <param name="Succeeded">Whether the cycle completed without errors.</param>
/// <param name="Message">Human readable summary.</param>
/// <param name="CompletedUtc">When the cycle finished.</param>
public sealed record SyncResult(
    int VehiclesSynced,
    int SnapshotsStored,
    int TripsUpserted,
    bool Succeeded,
    string? Message,
    DateTimeOffset CompletedUtc);
