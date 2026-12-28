using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>One measured trip, the input of the calibration.</summary>
/// <param name="DistanceKm">Trip distance.</param>
/// <param name="SpeedKmh">Average speed.</param>
/// <param name="HeadwindKmh">Wind component along the driving direction (negative is tailwind).</param>
/// <param name="TemperatureC">Air temperature during the trip.</param>
/// <param name="EnergyKwh">Energy used by the trip.</param>
public sealed record CalibrationSample(
    double DistanceKm,
    double SpeedKmh,
    double HeadwindKmh,
    double TemperatureC,
    double EnergyKwh);

/// <summary>The outcome of a fit, before it is stored.</summary>
/// <param name="Crr">Rolling-resistance coefficient.</param>
/// <param name="Cda">Drag area in square metres.</param>
/// <param name="AuxKw">Always-on power in kilowatts.</param>
/// <param name="HeatKwPerC">Extra heating power per degree below 20 °C.</param>
/// <param name="Samples">Trips used for the fit.</param>
/// <param name="HoldoutSamples">Trips kept out of the fit.</param>
/// <param name="RmseKwhPer100Km">Root-mean-square error on the hold-out set.</param>
/// <param name="R2">Coefficient of determination over all samples.</param>
/// <param name="Plausible">False when a coefficient left the physically sane range.</param>
public sealed record CalibrationFitResult(
    double Crr,
    double Cda,
    double AuxKw,
    double HeatKwPerC,
    int Samples,
    int HoldoutSamples,
    double RmseKwhPer100Km,
    double R2,
    bool Plausible);

/// <summary>
/// The stored, per-vehicle calibration of the route model: the fitted physical coefficients plus the
/// quality figures. A plan labels itself <c>calibrated</c> when this model is used.
/// </summary>
/// <param name="Vin">Vehicle.</param>
/// <param name="Crr">Rolling-resistance coefficient.</param>
/// <param name="Cda">Drag area in square metres.</param>
/// <param name="AuxKw">Always-on power in kilowatts.</param>
/// <param name="HeatKwPerC">Extra heating power per degree below 20 °C.</param>
/// <param name="MassKg">Mass the fit assumed.</param>
/// <param name="WindFactor">Share of the 10 m wind the car sees.</param>
/// <param name="Samples">Trips used for the fit.</param>
/// <param name="HoldoutSamples">Trips kept out of the fit.</param>
/// <param name="RmseKwhPer100Km">Root-mean-square error on the hold-out set.</param>
/// <param name="R2">Coefficient of determination over all samples.</param>
/// <param name="FittedUtc">When the fit ran.</param>
/// <param name="Version">Model version, so a future change can invalidate old rows.</param>
public sealed record RouteCalibrationModel(
    string Vin,
    double Crr,
    double Cda,
    double AuxKw,
    double HeatKwPerC,
    double MassKg,
    double WindFactor,
    int Samples,
    int HoldoutSamples,
    double RmseKwhPer100Km,
    double R2,
    DateTimeOffset FittedUtc,
    string Version)
{
    /// <summary>Version written by this build; a different value is ignored when reading.</summary>
    public const string CurrentVersion = "v1";

    /// <summary>True when every coefficient is inside the physically sane range.</summary>
    public bool IsPlausible =>
        Crr is >= 0.004 and <= 0.020 &&
        Cda is >= 0.30 and <= 1.50 &&
        AuxKw is >= 0 and <= 3.0 &&
        HeatKwPerC is >= 0 and <= 0.30;

    /// <summary>Serialises the model for <c>app_settings</c>.</summary>
    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>Reads a stored model, or returns <see langword="null"/> when absent, old or broken.</summary>
    /// <param name="json">Stored JSON.</param>
    public static RouteCalibrationModel? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var model = JsonSerializer.Deserialize<RouteCalibrationModel>(json);
            return model is { Version: CurrentVersion } ? model : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Energy per kilometre for the given conditions, in kWh/km.</summary>
    /// <param name="speedKmh">Average speed of the stretch.</param>
    /// <param name="headwindKmh">Wind component along the driving direction.</param>
    /// <param name="temperatureC">Air temperature; <see langword="null"/> means 20 °C.</param>
    /// <param name="extraKw">Additional power for climate control, in kilowatts.</param>
    public double ConsumptionPerKm(double speedKmh, double headwindKmh, double? temperatureC, double extraKw = 0)
    {
        var speed = Math.Max(speedKmh, 5);
        var velocity = speed / 3.6;
        var relative = Math.Max(velocity + (WindFactor * (headwindKmh / 3.6)), 0.5);

        var force = (Crr * MassKg * 9.81) + (0.5 * RouteCalibration.AirDensity * Cda * relative * relative);
        var driving = force / 3600d / RouteCalibration.Efficiency;
        var temperature = temperatureC ?? 20;
        var aux = (AuxKw + (HeatKwPerC * Math.Max(0, 20 - temperature)) + Math.Max(0, extraKw)) / speed;

        return driving + aux;
    }
}
