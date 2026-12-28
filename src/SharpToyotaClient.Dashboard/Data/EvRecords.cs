namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// The EV parameters used by the energy engine. Toyota only reports state of charge and range, so
/// kWh figures are derived from the usable battery capacity, and charging losses are either measured
/// through an external kWh counter or estimated with these efficiencies.
/// </summary>
/// <param name="BatteryCapacityKwh">Usable (net) battery capacity in kWh.</param>
/// <param name="PricePerKwh">Electricity price in euro per kWh.</param>
/// <param name="AcEfficiencyPercent">Grid-to-battery efficiency for AC charging.</param>
/// <param name="DcEfficiencyPercent">Charger-to-battery efficiency for DC fast charging.</param>
public sealed record EvParameters(
    double BatteryCapacityKwh,
    double PricePerKwh,
    double AcEfficiencyPercent,
    double DcEfficiencyPercent,
    double? ReferenceKwhPer100Km = null,
    string? ProfileName = null,
    double? MaxAcPowerKw = null,
    double? MaxDcPowerKw = null,
    double? GrossBatteryKwh = null,
    int? AcPhases = null)
{
    /// <summary>Clamps every value into a physically sane range.</summary>
    public EvParameters Sanitised() => new(
        BatteryCapacityKwh: Math.Clamp(BatteryCapacityKwh, 5, 250),
        PricePerKwh: Math.Clamp(PricePerKwh, 0, 10),
        AcEfficiencyPercent: Math.Clamp(AcEfficiencyPercent, 50, 100),
        DcEfficiencyPercent: Math.Clamp(DcEfficiencyPercent, 50, 100),
        ReferenceKwhPer100Km: ReferenceKwhPer100Km is > 0 and < 60 ? ReferenceKwhPer100Km : null,
        ProfileName: ProfileName,
        MaxAcPowerKw: MaxAcPowerKw is > 0 and < 100 ? MaxAcPowerKw : null,
        MaxDcPowerKw: MaxDcPowerKw is > 0 and < 500 ? MaxDcPowerKw : null,
        GrossBatteryKwh: GrossBatteryKwh is > 0 and < 250 ? GrossBatteryKwh : null,
        AcPhases: AcPhases is 1 or 3 ? AcPhases : null);

    /// <summary>Efficiency fraction for a charging power type (<c>ac</c> or <c>dc</c>).</summary>
    public double EfficiencyFraction(string? powerType) =>
        string.Equals(powerType, "dc", StringComparison.OrdinalIgnoreCase)
            ? DcEfficiencyPercent / 100d
            : AcEfficiencyPercent / 100d;
}

/// <summary>One detected charging session, derived from snapshots.</summary>
public sealed record ChargingSessionRecord
{
    public required string Id { get; init; }
    public required string Vin { get; init; }
    public required DateTimeOffset StartedUtc { get; init; }
    public DateTimeOffset? EndedUtc { get; init; }
    public int? StartSoc { get; init; }
    public int? EndSoc { get; init; }
    public double? StartOdometerKm { get; init; }
    public double? EndOdometerKm { get; init; }
    public int DurationMinutes { get; init; }

    /// <summary>Energy that actually reached the battery, from the SOC delta × capacity.</summary>
    public double BatteryKwh { get; init; }

    /// <summary>Energy taken from the grid/charger: measured, manual, or estimated.</summary>
    public double? MeteredKwh { get; init; }

    /// <summary>Where <see cref="MeteredKwh"/> comes from: <c>meter</c>, <c>manual</c> or <c>estimated</c>.</summary>
    public string MeterSource { get; init; } = "estimated";

    /// <summary>Energy lost between the plug and the battery (metered − battery).</summary>
    public double? LossKwh { get; init; }

    /// <summary>Battery energy divided by metered energy, in percent.</summary>
    public double? EfficiencyPercent { get; init; }

    /// <summary>Average power into the battery during the session, in kW.</summary>
    public double? AvgPowerKw { get; init; }

    /// <summary>Highest observed battery charging power between two snapshots, in kW.</summary>
    public double? PeakPowerKw { get; init; }

    /// <summary><c>ac</c>, <c>dc</c> or <c>unknown</c> (inferred from the observed power).</summary>
    public string PowerType { get; init; } = "unknown";

    /// <summary>Cost of the metered energy at the configured price.</summary>
    public double? Cost { get; init; }

    /// <summary>The price used for <see cref="Cost"/>.</summary>
    public double? PricePerKwh { get; init; }

    /// <summary>False while the car is still charging (the session is then shown live).</summary>
    public bool IsComplete { get; init; }

    public DateTimeOffset UpdatedUtc { get; init; }

    /// <summary>Loss as a percentage of the metered energy.</summary>
    public double? LossPercent =>
        MeteredKwh is > 0 && LossKwh is not null
            ? Math.Round(LossKwh.Value / MeteredKwh.Value * 100, 1)
            : null;
}

/// <summary>Energy attributed to one trip.</summary>
/// <param name="TripId">Trip identifier.</param>
/// <param name="Vin">Vehicle.</param>
/// <param name="StartedUtc">Trip start.</param>
/// <param name="DistanceKm">Trip distance.</param>
/// <param name="EnergyKwh">Energy used, in kWh.</param>
/// <param name="KwhPer100Km">Consumption, in kWh per 100 km.</param>
/// <param name="StartSoc">State of charge before the trip, when known.</param>
/// <param name="EndSoc">State of charge after the trip, when known.</param>
/// <param name="Method"><c>soc</c> when derived from snapshots, <c>estimate</c> otherwise.</param>
/// <param name="UpdatedUtc">When the row was written.</param>
public sealed record TripEnergyRecord(
    string TripId,
    string Vin,
    DateTimeOffset StartedUtc,
    double DistanceKm,
    double EnergyKwh,
    double? KwhPer100Km,
    int? StartSoc,
    int? EndSoc,
    string Method,
    DateTimeOffset UpdatedUtc);

/// <summary>A cumulative kWh reading from an external charger or wallbox.</summary>
/// <param name="Id">Deterministic id (vehicle + source + timestamp) so re-publishing is idempotent.</param>
/// <param name="Vin">Vehicle.</param>
/// <param name="Source">Counter name, e.g. <c>charger</c>.</param>
/// <param name="Kwh">Cumulative energy in kWh.</param>
/// <param name="ReportedUtc">When the counter had this value.</param>
public sealed record MeterReadingRecord(
    string Id,
    string Vin,
    string Source,
    double Kwh,
    DateTimeOffset ReportedUtc);

/// <summary>An ambient temperature reading, used for the temperature/efficiency analysis.</summary>
/// <param name="Id">Deterministic id.</param>
/// <param name="Vin">Vehicle.</param>
/// <param name="TempC">Temperature in degrees Celsius.</param>
/// <param name="ReportedUtc">Observation time.</param>
public sealed record AmbientTemperatureRecord(
    string Id,
    string Vin,
    double TempC,
    DateTimeOffset ReportedUtc);

/// <summary>One point of a charging curve: state of charge and the power observed since the last snapshot.</summary>
/// <param name="CapturedUtc">Snapshot time.</param>
/// <param name="Soc">State of charge at that moment, when reported.</param>
/// <param name="PowerKw">Battery power since the previous snapshot, when it can be derived.</param>
public sealed record ChargingCurvePoint(
    DateTimeOffset CapturedUtc,
    int? Soc,
    double? PowerKw);

/// <summary>Historical weather of one trip, used to calibrate the route model.</summary>
/// <param name="TripId">Trip the reading belongs to.</param>
/// <param name="Vin">Vehicle.</param>
/// <param name="TempC">Air temperature at departure.</param>
/// <param name="WindKmh">Wind speed at departure.</param>
/// <param name="WindFromDeg">Direction the wind came from, 0 = north.</param>
/// <param name="FetchedUtc">When the values were retrieved.</param>
public sealed record TripWeatherRecord(
    string TripId,
    string Vin,
    double? TempC,
    double? WindKmh,
    double? WindFromDeg,
    DateTimeOffset FetchedUtc);

/// <summary>Where the energy went during a period. All values are in kWh.</summary>
/// <param name="DrivingKwh">Energy attributed to trips.</param>
/// <param name="ClimateKwh">SOC drop while parked with climate control running.</param>
/// <param name="StandbyKwh">SOC drop while parked (vampire/standby drain).</param>
/// <param name="ChargingLossKwh">Energy lost while charging.</param>
public sealed record EnergyBudget(
    double DrivingKwh,
    double ClimateKwh,
    double StandbyKwh,
    double ChargingLossKwh)
{
    /// <summary>Total accounted energy.</summary>
    public double TotalKwh => DrivingKwh + ClimateKwh + StandbyKwh + ChargingLossKwh;
}

/// <summary>Efficiency of a group of trips (temperature or speed bucket).</summary>
/// <param name="Label">Human readable bucket label.</param>
/// <param name="TripCount">Number of trips in the bucket.</param>
/// <param name="DistanceKm">Total distance.</param>
/// <param name="EnergyKwh">Total energy.</param>
public sealed record EfficiencyBucket(
    string Label,
    int TripCount,
    double DistanceKm,
    double EnergyKwh)
{
    /// <summary>Consumption in kWh per 100 km, or <see langword="null"/> without distance.</summary>
    public double? KwhPer100Km =>
        DistanceKm > 0 ? Math.Round(EnergyKwh / DistanceKm * 100, 1) : null;
}

/// <summary>One month of the battery-health trend.</summary>
/// <param name="Month">First day of the month (UTC).</param>
/// <param name="EstimatedFullRangeKm">Median estimated range at 100% SOC for that month.</param>
/// <param name="Samples">Number of range/SOC samples the estimate is based on.</param>
public sealed record BatteryHealthPoint(
    DateOnly Month,
    double EstimatedFullRangeKm,
    int Samples);

/// <summary>One day of the energy chart.</summary>
/// <param name="Date">Calendar day (UTC).</param>
/// <param name="DistanceKm">Distance driven.</param>
/// <param name="DrivingKwh">Energy attributed to trips.</param>
/// <param name="ChargedKwh">Energy added to the battery by charging sessions.</param>
public sealed record DailyEnergyPoint(
    DateOnly Date,
    double DistanceKm,
    double DrivingKwh,
    double ChargedKwh);

/// <summary>Aggregated EV figures for a period, surfaced in the UI, API and MQTT.</summary>
public sealed record EnergySummary(
    int SessionCount,
    double ChargedKwh,
    double MeteredKwh,
    double LossKwh,
    double LossPercent,
    double DrivingKwh,
    double ClimateKwh,
    double StandbyKwh,
    double DistanceKm,
    double KwhPer100Km,
    double Cost,
    double CostPer100Km,
    double? LastSessionKwh,
    double? LastSessionLossPercent,
    double? LastSessionPowerKw,
    double? EstimatedFullRangeKm,
    DateTimeOffset ComputedUtc,
    bool LastSessionIsOpen = false);

/// <summary>Everything the energy page needs in one round trip.</summary>
/// <param name="Vin">Vehicle.</param>
/// <param name="FromUtc">Start of the period.</param>
/// <param name="ToUtc">End of the period.</param>
/// <param name="Parameters">Effective EV parameters.</param>
/// <param name="Summary">Aggregated figures.</param>
/// <param name="Sessions">Charging sessions in the period, newest first.</param>
/// <param name="TripEnergy">Trip energy rows in the period.</param>
/// <param name="Trips">Trips in the period, decorated with <see cref="TripRecord.EnergyKwh"/>.</param>
/// <param name="Budget">Energy budget for the period.</param>
/// <param name="TemperatureBuckets">Efficiency grouped by ambient temperature.</param>
/// <param name="SpeedBuckets">Efficiency grouped by average speed.</param>
/// <param name="Daily">Daily driving and charging energy.</param>
public sealed record EvReport(
    string Vin,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    EvParameters Parameters,
    EnergySummary Summary,
    IReadOnlyList<ChargingSessionRecord> Sessions,
    IReadOnlyList<TripEnergyRecord> TripEnergy,
    IReadOnlyList<TripRecord> Trips,
    EnergyBudget Budget,
    IReadOnlyList<EfficiencyBucket> TemperatureBuckets,
    IReadOnlyList<EfficiencyBucket> SpeedBuckets,
    IReadOnlyList<DailyEnergyPoint> Daily,
    IReadOnlyList<BatteryHealthPoint> BatteryHealth);
