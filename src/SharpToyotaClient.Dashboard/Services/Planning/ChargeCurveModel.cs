using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>A state-of-charge to power curve, expressed as a fraction of the car's maximum power.</summary>
/// <param name="Points">Points sorted by SOC; the fraction is 0..1 of the maximum power.</param>
/// <param name="Source"><c>measured</c> when built from the car's own sessions, else <c>default</c>.</param>
public sealed record ChargeCurve(IReadOnlyList<(double Soc, double Fraction)> Points, string Source)
{
    /// <summary>True when the curve comes from the vehicle's own charging sessions.</summary>
    public bool IsMeasured => !string.Equals(Source, "default", StringComparison.OrdinalIgnoreCase);

    /// <summary>The fraction of maximum power at a state of charge, by linear interpolation.</summary>
    /// <param name="socPercent">State of charge in percent.</param>
    public double PowerFractionAt(double socPercent)
    {
        if (Points.Count == 0)
        {
            return 0;
        }

        if (socPercent <= Points[0].Soc)
        {
            return Points[0].Fraction;
        }

        if (socPercent >= Points[^1].Soc)
        {
            return Points[^1].Fraction;
        }

        for (var index = 1; index < Points.Count; index++)
        {
            if (socPercent > Points[index].Soc)
            {
                continue;
            }

            var from = Points[index - 1];
            var to = Points[index];
            var span = to.Soc - from.Soc;
            return span <= 0 ? to.Fraction : from.Fraction + ((to.Fraction - from.Fraction) * ((socPercent - from.Soc) / span));
        }

        return Points[^1].Fraction;
    }

    /// <summary>
    /// Typical DC taper for a modern EV, used when the car has no measured session yet: full power to
    /// 50%, then a linear fall to 45% of it at 80% and 10% near 100%.
    /// </summary>
    public static ChargeCurve Default { get; } = new(
        [
            (0, 1.0),
            (50, 1.0),
            (60, 0.85),
            (70, 0.65),
            (80, 0.45),
            (90, 0.25),
            (100, 0.10),
        ],
        "default");

    /// <summary>Builds a normalised curve from measured session points, or the default.</summary>
    /// <param name="points">Curve points of one session (SOC + observed power).</param>
    /// <param name="maxPowerKw">Reference power the fractions are normalised to.</param>
    /// <param name="source">Source label for the resulting curve.</param>
    public static ChargeCurve FromMeasured(
        IReadOnlyList<ChargingCurvePoint>? points,
        double maxPowerKw,
        string source = "measured")
    {
        if (points is null || maxPowerKw <= 0)
        {
            return Default;
        }

        var measured = points
            .Where(point => point.Soc is >= 0 and <= 100 && point.PowerKw is > 1)
            .Select(point => (Soc: (double)point.Soc!.Value, Fraction: Math.Clamp(point.PowerKw!.Value / maxPowerKw, 0.02, 1.0)))
            .OrderBy(point => point.Soc)
            .ToList();

        if (measured.Count < 3)
        {
            return Default;
        }

        // Thin the session to at most 12 points so the interpolation stays cheap and monotone.
        var step = Math.Max(1, measured.Count / 12);
        var thinned = measured.Where((_, index) => index % step == 0).ToList();
        if (thinned[^1].Soc < measured[^1].Soc)
        {
            thinned.Add(measured[^1]);
        }

        return new ChargeCurve(thinned, source);
    }
}

/// <summary>Charging time estimation from a curve, capped by the station and the car.</summary>
public static class ChargeCurveModel
{
    /// <summary>Highest state of charge the planner will charge to.</summary>
    public const double MaxSoc = 90;

    /// <summary>Below this power a charger is no longer worth waiting for.</summary>
    internal const double TaperCutoffKw = 12;

    /// <summary>Minutes needed to go from one state of charge to another.</summary>
    /// <param name="fromSoc">State of charge on arrival.</param>
    /// <param name="toSoc">State of charge wanted on departure (capped at <see cref="MaxSoc"/>).</param>
    /// <param name="capacityKwh">Usable battery capacity.</param>
    /// <param name="maxPowerKw">Effective power: the station capped by the car.</param>
    /// <param name="curve">Curve to use; <see langword="null"/> falls back to <see cref="ChargeCurve.Default"/>.</param>
    /// <param name="maxSoc">Highest allowed state of charge.</param>
    public static double MinutesToCharge(
        double fromSoc,
        double toSoc,
        double capacityKwh,
        double maxPowerKw,
        ChargeCurve? curve = null,
        double maxSoc = MaxSoc)
    {
        var start = Math.Clamp(fromSoc, 0, 100);
        var target = Math.Clamp(Math.Min(toSoc, maxSoc), 0, 100);
        if (target <= start || capacityKwh <= 0 || maxPowerKw <= 0)
        {
            return 0;
        }

        var effective = curve ?? ChargeCurve.Default;
        var minutes = 0d;
        for (var soc = Math.Floor(start); soc < target; soc += 1)
        {
            var fraction = effective.PowerFractionAt(soc + 0.5);
            var power = maxPowerKw * fraction;
            if (power < TaperCutoffKw)
            {
                break;
            }

            minutes += capacityKwh * 0.01 / power * 60;
        }

        return Math.Round(minutes, 1);
    }
}
