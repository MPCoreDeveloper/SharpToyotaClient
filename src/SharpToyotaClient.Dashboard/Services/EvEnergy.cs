using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Pure EV energy accounting: turns state-of-charge snapshots into charging sessions, kWh, losses,
/// trip consumption and an energy budget. No database or network access, so every rule is testable.
/// </summary>
/// <remarks>
/// Toyota exposes state of charge (%), range and charging status, but no energy counters. Every kWh
/// figure therefore derives from <see cref="EvParameters.BatteryCapacityKwh"/>. Charging losses are
/// <b>measured</b> when an external cumulative kWh counter is available (MQTT
/// <c>…/input/charger_energy</c> or a manual per-session reading) and otherwise <b>estimated</b> with
/// the configured AC/DC efficiency; the session records which of the two applies.
/// </remarks>
public static class EvEnergy
{
    /// <summary>Fallback consumption used when no snapshot brackets a trip, in kWh per 100 km.</summary>
    public const double DefaultConsumptionKwhPer100Km = 18.0;

    /// <summary>Snapshots further apart than this close an open charging session.</summary>
    public static readonly TimeSpan MaxSessionGap = TimeSpan.FromHours(6);

    /// <summary>True when the raw Toyota charging status means the battery is actively charging.</summary>
    public static bool IsCharging(string? chargingStatus)
    {
        if (string.IsNullOrWhiteSpace(chargingStatus))
        {
            return false;
        }

        var value = chargingStatus.Trim().ToUpperInvariant();
        if (value.StartsWith("NOT_", StringComparison.Ordinal) ||
            value.Contains("COMPLETE", StringComparison.Ordinal))
        {
            return false;
        }

        return value.Contains("CHARGING", StringComparison.Ordinal);
    }

    /// <summary>Converts a state-of-charge delta to energy, clamped at zero.</summary>
    public static double EnergyForSocDelta(int? fromSoc, int? toSoc, double capacityKwh)
    {
        if (fromSoc is null || toSoc is null || capacityKwh <= 0)
        {
            return 0;
        }

        return Math.Max(0, toSoc.Value - fromSoc.Value) / 100d * capacityKwh;
    }

    /// <summary>Deterministic session id so re-detection updates the same row.</summary>
    public static string SessionId(string vin, DateTimeOffset started) =>
        $"{vin}-{started.ToUnixTimeSeconds()}";

    /// <summary>Snapshots ordered by capture time, one per timestamp (the newest stored row wins).</summary>
    /// <summary>Detects charging sessions from snapshots, newest first.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="snapshots">Snapshots of that vehicle (any order).</param>
    /// <param name="parameters">Capacity, price and efficiencies.</param>
    /// <param name="meterReadings">Cumulative kWh counter readings, used to measure losses.</param>
    /// <param name="overrides">Manual meter reading per session id, wins over counter readings.</param>
    /// <param name="now">Clock override for tests.</param>
    public static IReadOnlyList<ChargingSessionRecord> DetectSessions(
        string vin,
        IEnumerable<SnapshotRecord> snapshots,
        EvParameters parameters,
        IReadOnlyList<MeterReadingRecord>? meterReadings = null,
        IReadOnlyDictionary<string, double>? overrides = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var settings = parameters.Sanitised();
        var stamp = now ?? DateTimeOffset.UtcNow;
        var points = Ordered(snapshots);
        var raw = new List<(SnapshotRecord First, SnapshotRecord Last, bool Complete, List<SnapshotRecord> Points)>();
        List<SnapshotRecord>? current = null;

        foreach (var point in points)
        {
            var charging = IsCharging(point.ChargingStatus);

            if (charging && current is not null &&
                point.CapturedUtc - current[^1].CapturedUtc > MaxSessionGap)
            {
                raw.Add((current[0], current[^1], false, current));
                current = null;
            }

            if (charging)
            {
                current ??= [];
                current.Add(point);
            }
            else if (current is not null)
            {
                // The first non-charging snapshot carries the final state of charge.
                var terminated = new List<SnapshotRecord>(current) { point };
                raw.Add((current[0], point, true, terminated));
                current = null;
            }
        }

        if (current is not null)
        {
            raw.Add((current[0], current[^1], false, current));
        }

        var sessions = new List<ChargingSessionRecord>(raw.Count);
        foreach (var (first, last, complete, sessionPoints) in raw)
        {
            // Toyota sometimes reports the first charging snapshot before it reports a battery level;
            // take the first/last point that actually carries a state of charge.
            var startPoint = sessionPoints.FirstOrDefault(point => point.BatteryLevel is not null);
            var endPoint = sessionPoints.LastOrDefault(point => point.BatteryLevel is not null);

            if (startPoint?.BatteryLevel is not { } startSoc || endPoint?.BatteryLevel is not { } endSoc ||
                endPoint.CapturedUtc <= startPoint.CapturedUtc)
            {
                continue;
            }

            var batteryKwh = EnergyForSocDelta(startSoc, endSoc, settings.BatteryCapacityKwh);
            if (batteryKwh < 0.05)
            {
                continue;
            }

            var durationMinutes = Math.Max(1, (int)Math.Round((last.CapturedUtc - first.CapturedUtc).TotalMinutes));
            var peak = PeakPowerKw(sessionPoints, settings.BatteryCapacityKwh);
            var avgPower = batteryKwh / (durationMinutes / 60d);
            var powerType = Math.Max(avgPower, peak ?? 0) >= 30 ? "dc" : "ac";
            var id = SessionId(vin, first.CapturedUtc);

            double? metered = null;
            var source = "estimated";

            if (overrides is not null && overrides.TryGetValue(id, out var manual) && manual > 0)
            {
                metered = manual;
                source = "manual";
            }
            else if (meterReadings is { Count: > 0 } &&
                     MeterDelta(meterReadings, first.CapturedUtc, last.CapturedUtc, complete) is { } measured)
            {
                metered = measured;
                source = "meter";
            }

            metered ??= batteryKwh / settings.EfficiencyFraction(powerType);
            var loss = Math.Max(0, metered.Value - batteryKwh);

            sessions.Add(new ChargingSessionRecord
            {
                Id = id,
                Vin = vin,
                StartedUtc = first.CapturedUtc,
                EndedUtc = complete ? last.CapturedUtc : null,
                StartSoc = startSoc,
                EndSoc = endSoc,
                StartOdometerKm = first.OdometerKm,
                EndOdometerKm = last.OdometerKm,
                DurationMinutes = durationMinutes,
                BatteryKwh = Math.Round(batteryKwh, 2),
                MeteredKwh = Math.Round(metered.Value, 2),
                MeterSource = source,
                LossKwh = Math.Round(loss, 2),
                EfficiencyPercent = metered > 0 ? Math.Round(batteryKwh / metered.Value * 100, 1) : null,
                AvgPowerKw = Math.Round(avgPower, 2),
                PeakPowerKw = peak,
                PowerType = powerType,
                Cost = Math.Round(metered.Value * settings.PricePerKwh, 2),
                PricePerKwh = settings.PricePerKwh,
                IsComplete = complete,
                UpdatedUtc = stamp,
            });
        }

        return sessions.OrderByDescending(session => session.StartedUtc).ToList();
    }

    /// <summary>Highest observed charging power between two consecutive snapshots.</summary>
    private static double? PeakPowerKw(List<SnapshotRecord> points, double capacityKwh)
    {
        double? peak = null;

        for (var index = 1; index < points.Count; index++)
        {
            var hours = (points[index].CapturedUtc - points[index - 1].CapturedUtc).TotalHours;
            if (hours <= 0 || hours > 2)
            {
                continue;
            }

            var energy = EnergyForSocDelta(points[index - 1].BatteryLevel, points[index].BatteryLevel, capacityKwh);
            if (energy <= 0)
            {
                continue;
            }

            var power = energy / hours;
            if (peak is null || power > peak.Value)
            {
                peak = Math.Round(power, 2);
            }
        }

        return peak;
    }

    /// <summary>
    /// Energy between the plug and the battery from a cumulative kWh counter: the last reading at or
    /// before the session start and the first reading at or after its end (the newest reading for a
    /// session that is still running). Counter resets and implausibly long gaps are rejected.
    /// </summary>
    private static double? MeterDelta(
        IReadOnlyList<MeterReadingRecord> readings,
        DateTimeOffset start,
        DateTimeOffset end,
        bool complete)
    {
        var groups = readings
            .GroupBy(reading => reading.Source, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key.Equals("charger", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var ordered = group.OrderBy(reading => reading.ReportedUtc).ToList();
            var before = ordered.LastOrDefault(reading => reading.ReportedUtc <= start);
            if (before is null)
            {
                continue;
            }

            var after = complete
                ? ordered.FirstOrDefault(reading => reading.ReportedUtc >= end)
                : ordered.LastOrDefault(reading => reading.ReportedUtc >= start);

            if (after is null || after.ReportedUtc <= before.ReportedUtc)
            {
                continue;
            }

            var delta = after.Kwh - before.Kwh;
            if (delta <= 0 || after.ReportedUtc - before.ReportedUtc > TimeSpan.FromHours(36))
            {
                continue;
            }

            return Math.Round(delta, 2);
        }

        return null;
    }

    private static List<SnapshotRecord> Ordered(IEnumerable<SnapshotRecord> snapshots)
    {
        var ordered = new List<SnapshotRecord>();
        foreach (var snapshot in snapshots
                     .OrderBy(item => item.CapturedUtc)
                     .ThenBy(item => item.StoredUtc))
        {
            if (ordered.Count > 0 && ordered[^1].CapturedUtc == snapshot.CapturedUtc)
            {
                ordered[^1] = snapshot;
            }
            else
            {
                ordered.Add(snapshot);
            }
        }

        return ordered;
    }

    /// <summary>
    /// Attributes energy to trips using the state-of-charge drop between the last snapshot before the
    /// trip and the first one after it. When that pair is missing (or the implied consumption is
    /// implausible, which happens on very short trips with 1% SOC resolution), the distance and a
    /// configurable fallback consumption are used instead and the row is marked <c>estimate</c>.
    /// </summary>
    public static IReadOnlyList<TripEnergyRecord> EstimateTripEnergy(
        string vin,
        IEnumerable<TripRecord> trips,
        IEnumerable<SnapshotRecord> snapshots,
        EvParameters parameters,
        double fallbackKwhPer100Km = DefaultConsumptionKwhPer100Km,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(snapshots);

        var capacity = parameters.Sanitised().BatteryCapacityKwh;
        var points = Ordered(snapshots).Where(point => point.BatteryLevel is not null).ToList();
        var stamp = now ?? DateTimeOffset.UtcNow;
        var results = new List<TripEnergyRecord>();

        foreach (var trip in trips.Where(trip => trip.DistanceKm > 0).OrderBy(trip => trip.StartedUtc))
        {
            var ended = trip.EndedUtc ?? trip.StartedUtc.AddMinutes(Math.Max(1, trip.DurationMinutes));

            var before = points.LastOrDefault(point =>
                point.CapturedUtc <= trip.StartedUtc &&
                trip.StartedUtc - point.CapturedUtc <= TimeSpan.FromHours(6));

            var after = points.FirstOrDefault(point =>
                point.CapturedUtc >= ended &&
                point.CapturedUtc - ended <= TimeSpan.FromHours(8));

            var energy = 0d;
            var method = "estimate";
            var startSoc = before?.BatteryLevel;
            var endSoc = after?.BatteryLevel;

            if (startSoc is { } a && endSoc is { } b && a > b)
            {
                // EnergyForSocDelta measures "to − from", so pass the lower SOC first for a drop.
                var used = EnergyForSocDelta(b, a, capacity);
                var per100 = used / trip.DistanceKm * 100;
                if (per100 is >= 3 and <= 60)
                {
                    energy = used;
                    method = "soc";
                }
            }

            if (energy <= 0)
            {
                energy = trip.DistanceKm * Math.Clamp(fallbackKwhPer100Km, 5, 45) / 100d;
            }

            results.Add(new TripEnergyRecord(
                TripId: trip.TripId,
                Vin: vin,
                StartedUtc: trip.StartedUtc,
                DistanceKm: trip.DistanceKm,
                EnergyKwh: Math.Round(energy, 2),
                KwhPer100Km: Math.Round(energy / trip.DistanceKm * 100, 1),
                StartSoc: startSoc,
                EndSoc: endSoc,
                Method: method,
                UpdatedUtc: stamp));
        }

        return results;
    }

    /// <summary>
    /// Builds the charging curve of a session: state of charge plus the battery power observed between
    /// consecutive snapshots. Useful for spotting the DC taper of a bZ4X or a drop to 3.7 kW on AC.
    /// </summary>
    public static IReadOnlyList<ChargingCurvePoint> BuildPowerCurve(
        IEnumerable<SnapshotRecord> snapshots,
        double capacityKwh)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        var points = Ordered(snapshots).Where(point => point.BatteryLevel is not null).ToList();
        var capacity = Math.Max(0, capacityKwh);
        var curve = new List<ChargingCurvePoint>(points.Count);

        for (var index = 0; index < points.Count; index++)
        {
            double? power = null;

            if (index > 0)
            {
                var previous = points[index - 1];
                var hours = (points[index].CapturedUtc - previous.CapturedUtc).TotalHours;
                if (hours is > 0 and <= 2)
                {
                    var energy = EnergyForSocDelta(previous.BatteryLevel, points[index].BatteryLevel, capacity);
                    if (energy > 0)
                    {
                        power = Math.Round(energy / hours, 2);
                    }
                }
            }

            curve.Add(new ChargingCurvePoint(points[index].CapturedUtc, points[index].BatteryLevel, power));
        }

        return curve;
    }

    /// <summary>
    /// Splits the energy use of a period into driving, climate, standby and charging losses. The
    /// parked buckets come from SOC drops between snapshots while the odometer did not move; that is
    /// what makes standby drain and pre-conditioning visible instead of hiding them in "consumption".
    /// </summary>
    public static EnergyBudget BuildBudget(
        IEnumerable<SnapshotRecord> snapshots,
        IEnumerable<TripEnergyRecord> tripEnergy,
        double capacityKwh,
        IEnumerable<ChargingSessionRecord>? sessions = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(tripEnergy);

        var points = Ordered(snapshots);
        var capacity = Math.Max(0, capacityKwh);
        var climate = 0d;
        var standby = 0d;

        for (var index = 1; index < points.Count; index++)
        {
            var previous = points[index - 1];
            var current = points[index];
            var gap = current.CapturedUtc - previous.CapturedUtc;

            if (gap <= TimeSpan.Zero || gap > TimeSpan.FromHours(12) ||
                IsCharging(previous.ChargingStatus) || IsCharging(current.ChargingStatus) ||
                previous.BatteryLevel is not { } fromSoc || current.BatteryLevel is not { } toSoc ||
                toSoc >= fromSoc)
            {
                continue;
            }

            if (previous.OdometerKm is { } beforeOdometer && current.OdometerKm is { } afterOdometer &&
                afterOdometer - beforeOdometer > 0.3)
            {
                // Moving: already attributed to a trip.
                continue;
            }

            var energy = (fromSoc - toSoc) / 100d * capacity;
            if (previous.ClimateOn == true || current.ClimateOn == true)
            {
                climate += energy;
            }
            else
            {
                standby += energy;
            }
        }

        return new EnergyBudget(
            DrivingKwh: Math.Round(tripEnergy.Sum(trip => trip.EnergyKwh), 2),
            ClimateKwh: Math.Round(climate, 2),
            StandbyKwh: Math.Round(standby, 2),
            ChargingLossKwh: Math.Round((sessions ?? []).Sum(session => session.LossKwh ?? 0), 2));
    }

    /// <summary>Groups trip efficiency by the ambient temperature at departure (readings within 6 h).</summary>
    public static IReadOnlyList<EfficiencyBucket> ByTemperature(
        IEnumerable<TripRecord> trips,
        IEnumerable<TripEnergyRecord> tripEnergy,
        IEnumerable<AmbientTemperatureRecord> temperatures)
    {
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(tripEnergy);
        ArgumentNullException.ThrowIfNull(temperatures);

        var energyByTrip = ToTripMap(tripEnergy);
        var readings = temperatures.OrderBy(reading => reading.ReportedUtc).ToList();
        var buckets = new[]
        {
            new BucketAccumulator("< 0 °C"),
            new BucketAccumulator("0–10 °C"),
            new BucketAccumulator("10–20 °C"),
            new BucketAccumulator("20–30 °C"),
            new BucketAccumulator("≥ 30 °C"),
        };

        foreach (var trip in trips)
        {
            if (!energyByTrip.TryGetValue(trip.TripId, out var energy))
            {
                continue;
            }

            var nearest = readings
                .Select(reading => (Reading: reading, Hours: Math.Abs((reading.ReportedUtc - trip.StartedUtc).TotalHours)))
                .Where(pair => pair.Hours <= 6)
                .OrderBy(pair => pair.Hours)
                .Select(pair => pair.Reading)
                .FirstOrDefault();

            if (nearest is null)
            {
                continue;
            }

            var index = nearest.TempC switch
            {
                < 0 => 0,
                < 10 => 1,
                < 20 => 2,
                < 30 => 3,
                _ => 4,
            };

            buckets[index].Add(energy);
        }

        return buckets.Where(bucket => bucket.Count > 0).Select(bucket => bucket.ToRecord()).ToList();
    }

    /// <summary>Groups trip efficiency by average speed.</summary>
    public static IReadOnlyList<EfficiencyBucket> BySpeed(
        IEnumerable<TripRecord> trips,
        IEnumerable<TripEnergyRecord> tripEnergy)
    {
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(tripEnergy);

        var energyByTrip = ToTripMap(tripEnergy);
        var buckets = new[]
        {
            new BucketAccumulator("< 30 km/h"),
            new BucketAccumulator("30–50 km/h"),
            new BucketAccumulator("50–80 km/h"),
            new BucketAccumulator("80–110 km/h"),
            new BucketAccumulator("≥ 110 km/h"),
        };

        foreach (var trip in trips)
        {
            if (trip.AvgSpeedKmh is not { } speed || !energyByTrip.TryGetValue(trip.TripId, out var energy))
            {
                continue;
            }

            var index = speed switch
            {
                < 30 => 0,
                < 50 => 1,
                < 80 => 2,
                < 110 => 3,
                _ => 4,
            };

            buckets[index].Add(energy);
        }

        return buckets.Where(bucket => bucket.Count > 0).Select(bucket => bucket.ToRecord()).ToList();
    }

    private static Dictionary<string, TripEnergyRecord> ToTripMap(IEnumerable<TripEnergyRecord> tripEnergy) =>
        tripEnergy
            .GroupBy(record => record.TripId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Estimates the range the car would show at 100% by scaling the reported range with the state of
    /// charge (median of recent samples). A slowly falling value is an early battery-degradation signal.
    /// </summary>
    public static double? EstimateFullRangeKm(
        IEnumerable<SnapshotRecord> snapshots,
        DateTimeOffset? now = null,
        int days = 45)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var cutoff = (now ?? DateTimeOffset.UtcNow).AddDays(-Math.Clamp(days, 1, 365));

        var samples = snapshots
            .Where(snapshot => snapshot.CapturedUtc >= cutoff &&
                               snapshot.EvRangeKm is > 0 &&
                               snapshot.BatteryLevel is >= 20 and <= 95)
            .Select(snapshot => snapshot.EvRangeKm!.Value / (snapshot.BatteryLevel!.Value / 100d))
            .Where(value => value is >= 100 and <= 1000)
            .OrderBy(value => value)
            .ToList();

        return samples.Count < 3 ? null : Math.Round(samples[samples.Count / 2], 0);
    }

    /// <summary>
    /// Monthly battery-health trend: the median of `range ÷ SOC%` per month, limited to months with at
    /// least three samples. A slow decline over a year is a degradation signal; a cold month is not.
    /// </summary>
    public static IReadOnlyList<BatteryHealthPoint> EstimateFullRangeTrend(
        IEnumerable<SnapshotRecord> snapshots,
        DateTimeOffset? now = null,
        int months = 12)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var cutoff = (now ?? DateTimeOffset.UtcNow).AddMonths(-Math.Clamp(months, 1, 36)).Date;

        return snapshots
            .Where(snapshot => snapshot.CapturedUtc.UtcDateTime.Date >= cutoff &&
                               snapshot.EvRangeKm is > 0 &&
                               snapshot.BatteryLevel is >= 20 and <= 95)
            .Select(snapshot => new
            {
                snapshot.CapturedUtc,
                Estimate = snapshot.EvRangeKm!.Value / (snapshot.BatteryLevel!.Value / 100d),
            })
            .Where(sample => sample.Estimate is >= 100 and <= 1000)
            .GroupBy(sample => (sample.CapturedUtc.Year, sample.CapturedUtc.Month))
            .Where(group => group.Count() >= 3)
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var values = group.Select(sample => sample.Estimate).OrderBy(value => value).ToList();
                return new BatteryHealthPoint(
                    Month: new DateOnly(group.Key.Year, group.Key.Month, 1),
                    EstimatedFullRangeKm: Math.Round(values[values.Count / 2], 0),
                    Samples: values.Count);
            })
            .ToList();
    }

    /// <summary>Daily driving and charging energy for the bar chart.</summary>
    public static IReadOnlyList<DailyEnergyPoint> BuildDaily(
        IEnumerable<TripEnergyRecord> tripEnergy,
        IEnumerable<ChargingSessionRecord> sessions,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc)
    {
        ArgumentNullException.ThrowIfNull(tripEnergy);
        ArgumentNullException.ThrowIfNull(sessions);

        var trips = tripEnergy
            .GroupBy(record => DateOnly.FromDateTime(record.StartedUtc.UtcDateTime))
            .ToDictionary(group => group.Key, group => group.ToList());

        var charged = sessions
            .GroupBy(session => DateOnly.FromDateTime(session.StartedUtc.UtcDateTime))
            .ToDictionary(group => group.Key, group => group.Sum(session => session.BatteryKwh));

        var result = new List<DailyEnergyPoint>();
        var day = DateOnly.FromDateTime(fromUtc.UtcDateTime);
        var lastDay = DateOnly.FromDateTime(toUtc.UtcDateTime);

        while (day <= lastDay)
        {
            trips.TryGetValue(day, out var dayTrips);
            charged.TryGetValue(day, out var chargeKwh);

            if (dayTrips is not null || chargeKwh > 0)
            {
                result.Add(new DailyEnergyPoint(
                    Date: day,
                    DistanceKm: Math.Round(dayTrips?.Sum(trip => trip.DistanceKm) ?? 0, 1),
                    DrivingKwh: Math.Round(dayTrips?.Sum(trip => trip.EnergyKwh) ?? 0, 2),
                    ChargedKwh: Math.Round(chargeKwh, 2)));
            }

            day = day.AddDays(1);
        }

        return result;
    }

    /// <summary>Aggregates sessions, trips and budget into the summary shown everywhere.</summary>
    public static EnergySummary Summarise(
        IReadOnlyList<ChargingSessionRecord> sessions,
        IReadOnlyList<TripEnergyRecord> tripEnergy,
        EnergyBudget budget,
        double? estimatedFullRangeKm,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(tripEnergy);
        ArgumentNullException.ThrowIfNull(budget);

        var charged = sessions.Sum(session => session.BatteryKwh);
        var metered = sessions.Sum(session => session.MeteredKwh ?? 0);
        var loss = sessions.Sum(session => session.LossKwh ?? 0);
        var distance = tripEnergy.Sum(trip => trip.DistanceKm);
        var driving = tripEnergy.Sum(trip => trip.EnergyKwh);
        var cost = sessions.Sum(session => session.Cost ?? 0);
        var last = sessions.OrderByDescending(session => session.StartedUtc).FirstOrDefault();

        return new EnergySummary(
            SessionCount: sessions.Count,
            ChargedKwh: Round(charged, 2),
            MeteredKwh: Round(metered, 2),
            LossKwh: Round(loss, 2),
            LossPercent: metered > 0 ? Round(loss / metered * 100, 1) : 0,
            DrivingKwh: Round(driving, 2),
            ClimateKwh: Round(budget.ClimateKwh, 2),
            StandbyKwh: Round(budget.StandbyKwh, 2),
            DistanceKm: Round(distance, 1),
            KwhPer100Km: distance > 0 ? Round(driving / distance * 100, 1) : 0,
            Cost: Round(cost, 2),
            CostPer100Km: distance > 0 ? Round(cost / distance * 100, 2) : 0,
            LastSessionKwh: last?.BatteryKwh,
            LastSessionLossPercent: last?.LossPercent,
            LastSessionPowerKw: last?.AvgPowerKw,
            EstimatedFullRangeKm: estimatedFullRangeKm,
            ComputedUtc: now ?? DateTimeOffset.UtcNow,
            LastSessionIsOpen: last is { IsComplete: false });
    }

    private static double Round(double value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    private sealed class BucketAccumulator(string label)
    {
        private double _distance;
        private double _energy;

        public int Count { get; private set; }

        public void Add(TripEnergyRecord energy)
        {
            if (energy.DistanceKm <= 0)
            {
                return;
            }

            Count++;
            _distance += energy.DistanceKm;
            _energy += energy.EnergyKwh;
        }

        public EfficiencyBucket ToRecord() =>
            new(Label: label, TripCount: Count, DistanceKm: Round(_distance, 1), EnergyKwh: Round(_energy, 2));
    }
}
