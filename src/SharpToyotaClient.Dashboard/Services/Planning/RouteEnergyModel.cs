using System.Globalization;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>Everything the energy model needs besides the route and the forecast.</summary>
/// <param name="Parameters">Battery capacity, reference consumption and efficiencies.</param>
/// <param name="SpeedBuckets">The vehicle's measured efficiency per speed bucket (may be empty).</param>
/// <param name="TemperatureBuckets">The vehicle's measured efficiency per temperature bucket.</param>
/// <param name="StartSocPercent">State of charge at departure.</param>
/// <param name="StyleFactor">Multiplier on the predicted consumption (0.8 - 1.3).</param>
/// <param name="MassKg">Vehicle mass used for the climb term.</param>
/// <param name="Cda">Drag area used for the wind term, in square metres.</param>
/// <param name="AuxKw">Always-on auxiliary power, in kilowatts.</param>
/// <param name="ClimateKw">Climate power while it runs, in kilowatts.</param>
/// <param name="ClimateOn">Whether climate control runs for the whole trip.</param>
public sealed record RouteEnergyInputs(
    EvParameters Parameters,
    IReadOnlyList<EfficiencyBucket> SpeedBuckets,
    IReadOnlyList<EfficiencyBucket> TemperatureBuckets,
    double StartSocPercent,
    double StyleFactor = 1.0,
    double MassKg = 1950,
    double Cda = 0.75,
    double AuxKw = 0.35,
    double ClimateKw = 1.0,
    bool ClimateOn = false,
    RouteCalibrationModel? Calibration = null);

/// <summary>
/// The consumption model of the planner: the vehicle's own speed and temperature buckets as the
/// empirical base, with wind and elevation applied as physical increments.
/// </summary>
/// <remarks>
/// A pure physics model would need a drag coefficient, rolling resistance, mass and an HVAC map that
/// Toyota does not report; a pure lookup table cannot answer "what if there is headwind". The model
/// therefore uses the measured base (which already contains the average wind and elevation of those
/// trips) and adds only the <i>difference</i> that wind and terrain make on this route.
/// <para>
/// Per segment: <c>E = base(v)·d·m_temp·m_wind·style + E_climb − E_recuperation + (P_aux+P_climate)·t</c>.
/// </para>
/// </remarks>
public static class RouteEnergyModel
{
    /// <summary>Air density at sea level, in kg/m³.</summary>
    public const double AirDensity = 1.225;

    /// <summary>Speed at which the fallback reference consumption applies, in km/h.</summary>
    internal const double ReferenceSpeedKmh = 90;

    /// <summary>Fraction of the climb energy that reaches the wheels.</summary>
    internal const double DrivetrainEfficiency = 0.90;

    /// <summary>Fraction of the descent energy that is recuperated.</summary>
    internal const double RecuperationShare = 0.55;

    /// <summary>Part of the 10 m wind that the car actually experiences at road level.</summary>
    internal const double WindToRoadFactor = 0.60;

    /// <summary>Lower bound of the aerodynamic share of the consumption.</summary>
    internal const double MinAeroShare = 0.15;

    /// <summary>Upper bound of the aerodynamic share of the consumption.</summary>
    internal const double MaxAeroShare = 0.75;

    /// <summary>Largest reduction the wind may cause, so a forecast outlier cannot dominate the plan.</summary>
    internal const double MinWindFactor = 0.60;

    /// <summary>Largest increase the wind may cause.</summary>
    internal const double MaxWindFactor = 1.60;

    /// <summary>Consumption per 100 km for the requested speed, from buckets or the reference curve.</summary>
    /// <param name="speedKmh">Average speed of the stretch.</param>
    /// <param name="inputs">Model inputs.</param>
    public static double ConsumptionAtSpeed(double speedKmh, RouteEnergyInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return ConsumptionAtSpeed(speedKmh, inputs, SpeedAnchorsFromBuckets(inputs.SpeedBuckets));
    }

    /// <summary>Temperature multiplier relative to 20 °C, from buckets or a documented curve.</summary>
    /// <param name="temperatureC">Forecast temperature; <see langword="null"/> means unknown.</param>
    /// <param name="inputs">Model inputs.</param>
    public static double TemperatureFactor(double? temperatureC, RouteEnergyInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        if (temperatureC is not { } temperature)
        {
            return 1.0;
        }

        var anchors = TemperatureAnchorsFromBuckets(inputs.TemperatureBuckets);
        if (anchors.Count >= 2)
        {
            return Math.Clamp(Interpolate(anchors, temperature, 1.0), 0.85, 1.70);
        }

        var factor = temperature >= 20
            ? 1 + ((temperature - 20) * 0.010)
            : 1 + ((20 - temperature) * 0.025);

        return Math.Clamp(factor, 0.95, 1.60);
    }

    /// <summary>Wind multiplier for one stretch, based on its bearing and the forecast wind.</summary>
    /// <param name="speedKmh">Average speed of the stretch.</param>
    /// <param name="sample">Forecast at that point, or <see langword="null"/>.</param>
    /// <param name="bearingDeg">Driving direction of the stretch.</param>
    /// <param name="baseKwhPer100Km">Empirical consumption before the wind correction.</param>
    /// <param name="cda">Drag area in square metres.</param>
    public static double WindFactor(
        double speedKmh,
        RouteWeatherSample? sample,
        double bearingDeg,
        double baseKwhPer100Km,
        double cda)
    {
        if (sample?.WindSpeedKmh is not { } windSpeed || sample.WindFromDeg is not { } windFrom)
        {
            return 1.0;
        }

        var speed = Math.Max(speedKmh / 3.6, 3);
        var relative = speed + (WindToRoadFactor * HeadwindMs(windSpeed, windFrom, bearingDeg));
        if (relative <= 1)
        {
            return MinWindFactor;
        }

        var aeroForce = 0.5 * AirDensity * Math.Max(cda, 0.1) * speed * speed;
        var empiricalForce = Math.Max(baseKwhPer100Km, 1) * 36; // kWh/100 km -> N
        var share = Math.Clamp(aeroForce / empiricalForce, MinAeroShare, MaxAeroShare);

        var factor = 1 + (share * (((relative * relative) / (speed * speed)) - 1));
        return Math.Clamp(factor, MinWindFactor, MaxWindFactor);
    }

    /// <summary>Wind component along the driving direction in km/h; negative is a tailwind.</summary>
    /// <param name="windSpeedKmh">Forecast wind speed.</param>
    /// <param name="windFromDeg">Direction the wind comes from.</param>
    /// <param name="bearingDeg">Driving direction.</param>
    public static double HeadwindKmh(double? windSpeedKmh, double? windFromDeg, double bearingDeg) =>
        windSpeedKmh is { } speed && windFromDeg is { } from
            ? speed * Math.Cos((from - bearingDeg) * Math.PI / 180d)
            : 0;

    private static double HeadwindMs(double windSpeedKmh, double windFromDeg, double bearingDeg) =>
        (windSpeedKmh / 3.6) * Math.Cos((windFromDeg - bearingDeg) * Math.PI / 180d);


    /// <summary>Walks the route segment by segment and returns energy, the SOC curve and warnings.</summary>
    /// <param name="path">The route to simulate.</param>
    /// <param name="weather">Forecast samples along the route, ordered by distance.</param>
    /// <param name="inputs">Model inputs.</param>
    /// <param name="reserveSocPercent">State of charge that must remain on arrival.</param>
    public static RouteEnergyOutcome Calculate(
        RoutePath path,
        IReadOnlyList<RouteWeatherSample> weather,
        RouteEnergyInputs inputs,
        double reserveSocPercent)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentNullException.ThrowIfNull(inputs);

        var speedAnchors = SpeedAnchorsFromBuckets(inputs.SpeedBuckets);
        var temperatureAnchors = TemperatureAnchorsFromBuckets(inputs.TemperatureBuckets);
        var capacity = Math.Max(1, inputs.Parameters.BatteryCapacityKwh);
        var climateKw = inputs.AuxKw + (inputs.ClimateOn ? inputs.ClimateKw : 0);
        var calibration = inputs.Calibration is { IsPlausible: true } model ? model : null;

        var soc = Math.Clamp(inputs.StartSocPercent, 0, 100);
        var energy = 0d;
        var travelled = 0d;
        var legSize = Math.Max(5, Math.Ceiling(path.DistanceKm / 10));
        var legs = new List<RoutePlanLeg>();
        var steps = new List<RouteEnergySegment>(path.Segments.Count);
        LegAccumulator? leg = null;
        var warnings = new List<PlanWarning>();
        var breachedAt = double.NaN;
        var maxHeadwind = 0d;
        var maxSpeed = 0d;
        var weatherIndex = 0;

        foreach (var segment in path.Segments)
        {
            if (segment.DistanceKm <= 0)
            {
                continue;
            }

            var sample = NearestSample(weather, travelled + (segment.DistanceKm / 2), ref weatherIndex);
            var headwind = HeadwindKmh(sample?.WindSpeedKmh, sample?.WindFromDeg, segment.BearingDeg);

            maxHeadwind = Math.Max(maxHeadwind, Math.Abs(headwind));
            maxSpeed = Math.Max(maxSpeed, segment.SpeedKmh);

            var elevationKwh = ElevationKwh(segment.ClimbM, segment.DescentM, inputs.MassKg);
            double segmentKwh;

            if (calibration is not null)
            {
                // The fitted model already contains wind, temperature, auxiliary and heating power.
                var perKm = calibration.ConsumptionPerKm(
                    segment.SpeedKmh,
                    headwind,
                    sample?.TemperatureC,
                    inputs.ClimateOn ? inputs.ClimateKw : 0);

                var driving = perKm * segment.DistanceKm * inputs.StyleFactor;
                segmentKwh = Math.Max(driving + elevationKwh, segment.DistanceKm * 0.01);
            }
            else
            {
                var baseConsumption = ConsumptionAtSpeed(segment.SpeedKmh, inputs, speedAnchors);
                var temperature = TemperatureFactor(sample?.TemperatureC, inputs);
                var wind = WindFactor(segment.SpeedKmh, sample, segment.BearingDeg, baseConsumption, inputs.Cda);
                var drivingKwh = baseConsumption / 100d * segment.DistanceKm * temperature * wind * inputs.StyleFactor;
                var auxKwh = climateKw * (segment.DurationMinutes / 60d);
                segmentKwh = Math.Max(drivingKwh + elevationKwh + auxKwh, segment.DistanceKm * 0.01);
            }

            var socStart = soc;
            soc = Math.Max(0, soc - ((segmentKwh / capacity) * 100));
            energy += segmentKwh;
            steps.Add(new RouteEnergySegment(
                Math.Round(travelled, 3),
                Math.Round(travelled + segment.DistanceKm, 3),
                segmentKwh,
                segment.DurationMinutes));
            travelled += segment.DistanceKm;

            if (double.IsNaN(breachedAt) && soc < reserveSocPercent)
            {
                breachedAt = travelled;
            }

            leg ??= new LegAccumulator(travelled - segment.DistanceKm);
            leg.Add(segment, segmentKwh, socStart, soc, sample, headwind);
            if (leg.DistanceKm >= legSize)
            {
                legs.Add(leg.ToLeg());
                leg = null;
            }
        }

        if (leg is { DistanceKm: > 0 })
        {
            legs.Add(leg.ToLeg());
        }

        AddWarnings(
            warnings,
            breachedAt,
            reserveSocPercent,
            maxHeadwind,
            maxSpeed,
            path,
            speedAnchors,
            temperatureAnchors,
            calibrated: calibration is not null);

        var quality = calibration is not null
            ? "calibrated"
            : speedAnchors.Count >= 2 && temperatureAnchors.Count >= 2
                ? "measured"
                : speedAnchors.Count >= 2 ? "mixed" : "estimated_from_reference";

        return new RouteEnergyOutcome(
            Math.Round(energy, 2),
            Math.Round(soc, 1),
            legs,
            steps,
            warnings,
            quality);
    }

    private static void AddWarnings(
        List<PlanWarning> warnings,
        double breachedAtKm,
        double reserveSocPercent,
        double maxHeadwindKmh,
        double maxSpeedKmh,
        RoutePath path,
        IReadOnlyList<(double X, double Y)> speedAnchors,
        IReadOnlyList<(double X, double Y)> temperatureAnchors,
        bool calibrated)
    {
        if (!double.IsNaN(breachedAtKm))
        {
            warnings.Add(new PlanWarning(
                "reserve_breached",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The reserve of {reserveSocPercent:0.#}% is reached after {breachedAtKm:0.#} km.")));
        }

        if (maxHeadwindKmh >= 60)
        {
            warnings.Add(new PlanWarning(
                "strong_headwind",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The forecast includes up to {maxHeadwindKmh:0} km/h of headwind.")));
        }

        if (maxSpeedKmh >= 130)
        {
            warnings.Add(new PlanWarning(
                "high_speed",
                "The route includes stretches above 130 km/h; consumption grows quadratically with speed."));
        }

        if (!path.HasElevation)
        {
            warnings.Add(new PlanWarning(
                "elevation_unavailable",
                "The routing provider returned no elevation, so climbs are not included."));
        }

        if (calibrated)
        {
            return;
        }

        if (speedAnchors.Count < 2)
        {
            warnings.Add(new PlanWarning(
                "estimated_from_reference",
                "Not enough measured trips yet; the EV profile reference consumption is used."));
        }
        else if (temperatureAnchors.Count < 2)
        {
            warnings.Add(new PlanWarning(
                "temperature_from_curve",
                "No measured temperature buckets yet; the documented temperature curve is used."));
        }
    }

    /// <summary>Energy for climbing minus the part the descent gives back, in kWh.</summary>
    /// <param name="climbM">Metres climbed.</param>
    /// <param name="descentM">Metres descended.</param>
    /// <param name="massKg">Vehicle mass.</param>
    internal static double ElevationKwh(double climbM, double descentM, double massKg)
    {
        var mass = Math.Clamp(massKg, 500, 5000);
        var climb = Math.Max(0, climbM) * mass * 9.81 / 3_600_000d / DrivetrainEfficiency;
        var descent = Math.Max(0, descentM) * mass * 9.81 / 3_600_000d * RecuperationShare;
        return climb - descent;
    }

    private static RouteWeatherSample? NearestSample(
        IReadOnlyList<RouteWeatherSample> samples,
        double byDistanceKm,
        ref int index)
    {
        if (samples.Count == 0)
        {
            return null;
        }

        while (index + 1 < samples.Count &&
               Math.Abs(samples[index + 1].ByDistanceKm - byDistanceKm) <=
               Math.Abs(samples[index].ByDistanceKm - byDistanceKm))
        {
            index++;
        }

        return samples[index];
    }

    private static double ConsumptionAtSpeed(
        double speedKmh,
        RouteEnergyInputs inputs,
        IReadOnlyList<(double X, double Y)> anchors)
    {
        var speed = Math.Clamp(speedKmh, 10, 160);
        if (anchors.Count >= 2)
        {
            return Math.Max(Interpolate(anchors, speed, anchors[^1].Y), 1);
        }

        var reference = inputs.Parameters.ReferenceKwhPer100Km ?? 18.0;
        var x = speed / ReferenceSpeedKmh;
        return Math.Max(reference * (0.42 - (0.10 * x) + (0.68 * x * x)), 1);
    }

    /// <summary>
    /// Turns the measured speed buckets into (speed, kWh/100 km) anchors using the bucket label as the
    /// speed range, so no extra column is needed in the stored analysis.
    /// </summary>
    /// <param name="buckets">Buckets produced by <see cref="EvEnergy.BySpeed"/>.</param>
    internal static IReadOnlyList<(double X, double Y)> SpeedAnchorsFromBuckets(
        IReadOnlyList<EfficiencyBucket> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);

        var anchors = new List<(double X, double Y)>(buckets.Count);
        foreach (var bucket in buckets)
        {
            if (bucket.KwhPer100Km is not { } value)
            {
                continue;
            }

            var speed = Midpoint(bucket.Label, 10, 10);
            if (!double.IsNaN(speed))
            {
                anchors.Add((speed, value));
            }
        }

        return anchors.OrderBy(anchor => anchor.X).ToList();
    }

    /// <summary>
    /// Turns the measured temperature buckets into (temperature, multiplier) anchors, normalised on the
    /// distance-weighted average consumption of the same period.
    /// </summary>
    /// <param name="buckets">Buckets produced by <see cref="EvEnergy.ByTemperature"/>.</param>
    internal static IReadOnlyList<(double X, double Y)> TemperatureAnchorsFromBuckets(
        IReadOnlyList<EfficiencyBucket> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);

        var distance = buckets.Where(bucket => bucket.DistanceKm > 0).Sum(bucket => bucket.DistanceKm);
        var energy = buckets.Where(bucket => bucket.DistanceKm > 0).Sum(bucket => bucket.EnergyKwh);
        if (distance <= 0 || energy <= 0)
        {
            return [];
        }

        var average = energy / distance * 100;
        if (average <= 0)
        {
            return [];
        }

        var anchors = new List<(double X, double Y)>(buckets.Count);
        foreach (var bucket in buckets)
        {
            if (bucket.KwhPer100Km is not { } value)
            {
                continue;
            }

            var temperature = Midpoint(bucket.Label, 5, 5);
            if (!double.IsNaN(temperature))
            {
                anchors.Add((temperature, value / average));
            }
        }

        return anchors.OrderBy(anchor => anchor.X).ToList();
    }

    /// <summary>Linear interpolation between sorted anchors, clamped to the outer values.</summary>
    /// <param name="anchors">Sorted (x, y) pairs.</param>
    /// <param name="x">Value to look up.</param>
    /// <param name="fallback">Result when the list is empty.</param>
    internal static double Interpolate(IReadOnlyList<(double X, double Y)> anchors, double x, double fallback)
    {
        ArgumentNullException.ThrowIfNull(anchors);

        if (anchors.Count == 0)
        {
            return fallback;
        }

        if (x <= anchors[0].X)
        {
            return anchors[0].Y;
        }

        if (x >= anchors[^1].X)
        {
            return anchors[^1].Y;
        }

        for (var index = 1; index < anchors.Count; index++)
        {
            if (x > anchors[index].X)
            {
                continue;
            }

            var from = anchors[index - 1];
            var to = anchors[index];
            var span = to.X - from.X;
            return span <= 0 ? to.Y : from.Y + ((to.Y - from.Y) * ((x - from.X) / span));
        }

        return anchors[^1].Y;
    }

    /// <summary>Representative value of a range label such as <c>30–50 km/h</c> or <c>≥ 110</c>.</summary>
    /// <param name="label">Bucket label.</param>
    /// <param name="belowOffset">Offset below the single number for a <c>&lt;</c> label.</param>
    /// <param name="aboveOffset">Offset above the single number for a <c>≥</c> label.</param>
    internal static double Midpoint(string? label, double belowOffset, double aboveOffset)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return double.NaN;
        }

        var numbers = ExtractNumbers(label);
        if (numbers.Count == 0)
        {
            return double.NaN;
        }

        if (numbers.Count > 1)
        {
            return (numbers[0] + numbers[1]) / 2;
        }

        return label.TrimStart().StartsWith('<')
            ? numbers[0] - belowOffset
            : numbers[0] + aboveOffset;
    }

    /// <summary>Every positive number in a label, in order (used for the bucket ranges).</summary>
    /// <param name="label">Bucket label.</param>
    internal static IReadOnlyList<double> ExtractNumbers(string label)
    {
        ArgumentNullException.ThrowIfNull(label);

        var numbers = new List<double>(2);
        var start = -1;
        for (var index = 0; index < label.Length; index++)
        {
            var isNumberChar = char.IsAsciiDigit(label[index]) || (label[index] == '.' && start >= 0);
            if (isNumberChar && start < 0)
            {
                start = index;
            }
            else if (!isNumberChar && start >= 0)
            {
                if (double.TryParse(label[start..index], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    numbers.Add(value);
                }

                start = -1;
            }
        }

        if (start >= 0 &&
            double.TryParse(label[start..], NumberStyles.Float, CultureInfo.InvariantCulture, out var last))
        {
            numbers.Add(last);
        }

        return numbers;
    }

    /// <summary>Accumulates segments into one reporting leg of roughly the requested size.</summary>
    /// <param name="fromKm">Offset where the leg starts.</param>
    private sealed class LegAccumulator(double fromKm)
    {
        private readonly Dictionary<string, double> _classes = new(StringComparer.OrdinalIgnoreCase);
        private double _speedWeighted;
        private double _temperatureWeighted;
        private double _temperatureWeight;
        private double _windWeighted;
        private double _windWeight;
        private double _headwindWeighted;

        public double DistanceKm { get; private set; }

        public double EnergyKwh { get; private set; }

        public double SocStart { get; private set; }

        public double SocEnd { get; private set; }

        public double? SpeedLimitKmh { get; private set; }

        public double ClimbM { get; private set; }

        public double DescentM { get; private set; }

        public void Add(
            RouteSegment segment,
            double energyKwh,
            double socStart,
            double socEnd,
            RouteWeatherSample? sample,
            double headwindKmh)
        {
            if (DistanceKm == 0)
            {
                SocStart = socStart;
            }

            SocEnd = socEnd;
            DistanceKm += segment.DistanceKm;
            EnergyKwh += energyKwh;
            ClimbM += segment.ClimbM;
            DescentM += segment.DescentM;
            _speedWeighted += segment.SpeedKmh * segment.DistanceKm;
            _headwindWeighted += headwindKmh * segment.DistanceKm;

            if (segment.SpeedLimitKmh is { } limit && (SpeedLimitKmh is null || limit > SpeedLimitKmh))
            {
                SpeedLimitKmh = limit;
            }

            if (!string.IsNullOrWhiteSpace(segment.RoadClass))
            {
                _classes[segment.RoadClass] = _classes.GetValueOrDefault(segment.RoadClass) + segment.DistanceKm;
            }

            if (sample?.TemperatureC is { } temperature)
            {
                _temperatureWeighted += temperature * segment.DistanceKm;
                _temperatureWeight += segment.DistanceKm;
            }

            if (sample?.WindSpeedKmh is { } wind)
            {
                _windWeighted += wind * segment.DistanceKm;
                _windWeight += segment.DistanceKm;
            }
        }

        public RoutePlanLeg ToLeg() => new(
            Math.Round(fromKm, 1),
            Math.Round(fromKm + DistanceKm, 1),
            Math.Round(DistanceKm, 1),
            Math.Round(EnergyKwh, 2),
            Math.Round(SocStart, 1),
            Math.Round(SocEnd, 1),
            DistanceKm > 0 ? Math.Round(_speedWeighted / DistanceKm, 1) : 0,
            SpeedLimitKmh,
            _classes.Count == 0 ? null : _classes.MaxBy(pair => pair.Value).Key,
            Math.Round(ClimbM, 1),
            Math.Round(DescentM, 1),
            _temperatureWeight > 0 ? Math.Round(_temperatureWeighted / _temperatureWeight, 1) : null,
            _windWeight > 0 ? Math.Round(_windWeighted / _windWeight, 1) : null,
            DistanceKm > 0 ? Math.Round(_headwindWeighted / DistanceKm, 1) : null);
    }
}




