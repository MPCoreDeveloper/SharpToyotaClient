namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>Inputs of the charging plan.</summary>
/// <param name="BatteryCapacityKwh">Usable battery capacity.</param>
/// <param name="StartSocPercent">State of charge at departure.</param>
/// <param name="ReserveSocPercent">State of charge that must remain on arrival.</param>
/// <param name="MaxDcPowerKw">Highest DC power the car accepts.</param>
/// <param name="MaxAcPowerKw">Highest AC power the car accepts.</param>
/// <param name="MinDcKw">Lowest DC power considered a fast charger.</param>
/// <param name="Curve">Charging curve of the car.</param>
public sealed record ChargeContext(
    double BatteryCapacityKwh,
    double StartSocPercent,
    double ReserveSocPercent,
    double MaxDcPowerKw,
    double MaxAcPowerKw,
    double MinDcKw,
    ChargeCurve Curve);

/// <summary>The result of the charging plan.</summary>
/// <param name="Stops">Chosen stops, in order.</param>
/// <param name="ArrivalSocPercent">State of charge after the last stop.</param>
/// <param name="ChargingMinutes">Total charging time.</param>
/// <param name="Warnings">Remarks about gaps, AC-only stops or a capped stop count.</param>
public sealed record ChargePlan(
    IReadOnlyList<RouteChargeStop> Stops,
    double ArrivalSocPercent,
    double ChargingMinutes,
    IReadOnlyList<PlanWarning> Warnings);

/// <summary>
/// Chooses DC fast-charging stops along a route. The rule is "drive as far as the reserve allows,
/// then charge only enough to reach the farthest station after it", which keeps the number of stops
/// low and, because the measured curve tapers, the charging itself short.
/// </summary>
public static class ChargeStopPlanner
{
    /// <summary>Upper bound on stops, so a bad dataset cannot loop.</summary>
    internal const int MaxStops = 12;

    /// <summary>Plans the stops for a route that cannot be driven on the start charge.</summary>
    /// <param name="segments">Energy and time per step, in route order.</param>
    /// <param name="candidates">Charging stations already aligned to the route.</param>
    /// <param name="context">Car and policy inputs.</param>
    public static ChargePlan Plan(
        IReadOnlyList<RouteEnergySegment> segments,
        IReadOnlyList<ChargePoint> candidates,
        ChargeContext context)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(context);

        var distance = segments.Count == 0 ? 0 : segments[^1].ToKm;
        var capacity = Math.Max(1, context.BatteryCapacityKwh);
        var soc = Math.Clamp(context.StartSocPercent, 0, 100);
        var stops = new List<RouteChargeStop>();
        var warnings = new List<PlanWarning>();
        var chargingMinutes = 0d;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var position = 0d;

        if (distance <= 0)
        {
            return new ChargePlan([], soc, 0, warnings);
        }

        while (stops.Count < MaxStops)
        {
            if (SocAfter(soc, EnergyBetween(segments, position, distance), capacity) >= context.ReserveSocPercent)
            {
                break;
            }

            var next = PickNext(candidates, segments, context, soc, position, capacity, used);
            if (next is null)
            {
                var reach = Math.Min(
                    distance,
                    position + KmFor(soc - context.ReserveSocPercent, segments, position, capacity));

                warnings.Add(new PlanWarning(
                    "charging_gap",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"No charging station within reach before {reach:0} km; lower the reserve or pick another route.")));
                break;
            }

            var nextKm = next.AlongKm!.Value;
            var arrivalSoc = SocAfter(soc, EnergyBetween(segments, position, nextKm), capacity);
            var departureSoc = RequiredDeparture(segments, candidates, context, nextKm, distance, capacity);
            if (departureSoc <= arrivalSoc + 0.5)
            {
                warnings.Add(new PlanWarning(
                    "charging_not_needed",
                    "A stop was found but the plan did not need to charge there."));
                break;
            }

            var power = EffectivePower(next, context);
            var minutes = ChargeCurveModel.MinutesToCharge(
                arrivalSoc,
                departureSoc,
                capacity,
                power,
                context.Curve);

            if (!next.IsDc || next.PowerKw < context.MinDcKw)
            {
                warnings.Add(new PlanWarning(
                    "ac_charging",
                    "Only AC charging was reachable here; that stop takes much longer than a DC stop."));
            }

            if (departureSoc >= ChargeCurveModel.MaxSoc - 0.01)
            {
                warnings.Add(new PlanWarning(
                    "charging_to_full",
                    "A stop charges to the taper limit because the next leg is long."));
            }

            stops.Add(new RouteChargeStop(
                stops.Count + 1,
                next.Name,
                nextKm,
                next.Latitude,
                next.Longitude,
                Math.Round(power, 1),
                next.IsDc,
                Math.Round(arrivalSoc, 1),
                Math.Round(departureSoc, 1),
                minutes,
                next.Source));

            chargingMinutes += minutes;
            used.Add(next.Id);
            position = nextKm;
            soc = departureSoc;
        }

        if (stops.Count >= MaxStops)
        {
            warnings.Add(new PlanWarning(
                "stops_capped",
                $"The plan stopped after {MaxStops} charging stops; check the route or the charger coverage."));
        }

        var arrival = SocAfter(soc, EnergyBetween(segments, position, distance), capacity);
        return new ChargePlan(stops, Math.Round(arrival, 1), Math.Round(chargingMinutes, 1), warnings);
    }

    private static ChargePoint? PickNext(
        IReadOnlyList<ChargePoint> candidates,
        IReadOnlyList<RouteEnergySegment> segments,
        ChargeContext context,
        double soc,
        double position,
        double capacity,
        HashSet<string> used)
    {
        var reachable = candidates
            .Where(point => point.AlongKm is { } km && km > position + 0.5 && !used.Contains(point.Id))
            .Where(point => SocAfter(
                soc,
                EnergyBetween(segments, position, point.AlongKm!.Value),
                capacity) >= context.ReserveSocPercent)
            .ToList();

        if (reachable.Count == 0)
        {
            return null;
        }

        var fast = reachable.Where(point => point.IsDc && point.PowerKw >= context.MinDcKw).ToList();
        var pool = fast.Count > 0 ? fast : reachable;

        return pool
            .OrderByDescending(point => point.AlongKm)
            .ThenByDescending(point => point.PowerKw)
            .First();
    }

    private static double RequiredDeparture(
        IReadOnlyList<RouteEnergySegment> segments,
        IReadOnlyList<ChargePoint> candidates,
        ChargeContext context,
        double fromKm,
        double distance,
        double capacity)
    {
        var targets = candidates
            .Where(point => point.AlongKm is { } km && km > fromKm + 0.5)
            .Select(point => point.AlongKm!.Value)
            .Append(distance)
            .OrderByDescending(km => km);

        foreach (var target in targets)
        {
            var needed = context.ReserveSocPercent + (EnergyBetween(segments, fromKm, target) / capacity * 100);
            if (needed <= ChargeCurveModel.MaxSoc)
            {
                return Math.Max(needed, 1);
            }
        }

        return ChargeCurveModel.MaxSoc;
    }

    private static double EffectivePower(ChargePoint point, ChargeContext context) =>
        point.IsDc
            ? Math.Min(point.PowerKw, Math.Max(1, context.MaxDcPowerKw))
            : Math.Min(point.PowerKw, Math.Max(1, context.MaxAcPowerKw));

    private static double SocAfter(double soc, double energyKwh, double capacity) =>
        soc - (energyKwh / capacity * 100);

    private static double EnergyBetween(
        IReadOnlyList<RouteEnergySegment> segments,
        double fromKm,
        double toKm)
    {
        if (toKm <= fromKm)
        {
            return 0;
        }

        var energy = 0d;
        foreach (var segment in segments)
        {
            var span = segment.ToKm - segment.FromKm;
            if (span <= 0)
            {
                continue;
            }

            var overlap = Math.Min(toKm, segment.ToKm) - Math.Max(fromKm, segment.FromKm);
            if (overlap > 0)
            {
                energy += segment.EnergyKwh * (overlap / span);
            }
        }

        return energy;
    }

    /// <summary>Distance the car can still cover with the given SOC margin, relative to the position.</summary>
    private static double KmFor(
        double socPercent,
        IReadOnlyList<RouteEnergySegment> segments,
        double fromKm,
        double capacity)
    {
        var budget = Math.Max(0, socPercent) / 100 * capacity;
        var used = 0d;
        var position = fromKm;

        foreach (var segment in segments.Where(segment => segment.ToKm > fromKm))
        {
            var span = segment.ToKm - segment.FromKm;
            if (span <= 0)
            {
                continue;
            }

            var start = Math.Max(fromKm, segment.FromKm);
            var overlap = segment.ToKm - start;
            if (overlap <= 0)
            {
                continue;
            }

            var segmentEnergy = segment.EnergyKwh * (overlap / span);
            if (used + segmentEnergy >= budget)
            {
                var fraction = segmentEnergy > 0 ? (budget - used) / segmentEnergy : 0;
                return position + (overlap * fraction) - fromKm;
            }

            used += segmentEnergy;
            position = segment.ToKm;
        }

        return segments.Count == 0 ? 0 : segments[^1].ToKm - fromKm;
    }
}

