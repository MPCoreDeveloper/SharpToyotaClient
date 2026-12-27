using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Computes and caches the EV energy report: detects charging sessions, attributes trip energy,
/// stores the derived rows and answers the UI, JSON API and MQTT from one cache.
/// </summary>
/// <remarks>
/// A sync cycle calls <see cref="RefreshAsync"/> so the derived tables stay close to real time.
/// Reads are cached briefly to keep a Blazor page render from re-running the analysis for every
/// component on the page, and invalidated explicitly when an operator enters a meter reading.
/// </remarks>
public sealed class EvAnalyticsService(
    SnapshotRepository snapshots,
    TripRepository trips,
    EnergyRepository energy,
    EvSettingsProvider settings,
    IOptions<DashboardOptions> options,
    ILogger<EvAnalyticsService> logger)
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(45);

    /// <summary>Upper bound of the snapshot window used for detection (5-minute data adds up fast).</summary>
    public const int MaxAnalysisDays = 120;

    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresUtc, EvReport Report)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Builds the report for a period, using the cache unless <paramref name="refresh"/> is true.</summary>
    public async Task<EvReport> BuildReportAsync(
        string vin,
        int periodDays = 30,
        bool refresh = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vin);

        var days = Math.Clamp(periodDays, 1, 365);
        var key = $"{vin}:{days}";

        if (!refresh && TryGetCached(key, out var cached))
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && TryGetCached(key, out cached))
            {
                return cached;
            }

            var report = await ComputeAsync(vin, days, cancellationToken).ConfigureAwait(false);
            _cache[key] = (DateTimeOffset.UtcNow.Add(CacheLifetime), report);
            return report;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Recomputes and persists the derived energy for a vehicle (called after every sync).</summary>
    public async Task RefreshAsync(string vin, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vin);

        try
        {
            var lookback = Math.Clamp(options.Value.EnergyLookbackDays, 7, MaxAnalysisDays);
            await ComputeAsync(vin, lookback, cancellationToken).ConfigureAwait(false);
            Invalidate(vin);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Energy analytics must never break the Toyota sync cycle.
            logger.LogWarning(ex, "Energy analysis for {Vin} failed", vin);
        }
    }

    /// <summary>Aggregated figures for a period, used by MQTT discovery state topics.</summary>
    public async Task<EnergySummary> GetSummaryAsync(
        string vin,
        int periodDays = 30,
        CancellationToken cancellationToken = default) =>
        (await BuildReportAsync(vin, periodDays, false, cancellationToken).ConfigureAwait(false)).Summary;

    /// <summary>Trips in a range decorated with the derived energy per trip.</summary>
    public async Task<IReadOnlyList<TripRecord>> GetTripsWithEnergyAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var list = await trips.QueryAsync(vin, fromUtc, toUtc, limit, cancellationToken).ConfigureAwait(false);
        var derived = await energy.GetTripEnergyAsync(vin, fromUtc, toUtc, cancellationToken).ConfigureAwait(false);
        return Decorate(list, derived);
    }

    private bool TryGetCached(string key, out EvReport report)
    {
        if (_cache.TryGetValue(key, out var entry) && entry.ExpiresUtc > DateTimeOffset.UtcNow)
        {
            report = entry.Report;
            return true;
        }

        report = null!;
        return false;
    }

    private void Invalidate(string vin)
    {
        foreach (var key in _cache.Keys.Where(key => key.StartsWith(vin + ":", StringComparison.OrdinalIgnoreCase)))
        {
            _cache.TryRemove(key, out _);
        }
    }

    /// <summary>Drops every cached report, e.g. after the battery capacity or price changed.</summary>
    public void InvalidateAll()
    {
        foreach (var key in _cache.Keys)
        {
            _cache.TryRemove(key, out _);
        }
    }

    private async Task<EvReport> ComputeAsync(string vin, int periodDays, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var period = Math.Clamp(periodDays, 1, 365);
        var periodFrom = now.AddDays(-period);

        // Sessions are persisted, so a year-long report still shows older sessions; snapshot-based
        // detection is bounded to keep a SharpCoreDB single-file scan predictable.
        var analysisDays = Math.Clamp(Math.Max(period, options.Value.EnergyLookbackDays), 7, MaxAnalysisDays);
        var analysisFrom = now.AddDays(-analysisDays);

        var parameters = await settings.GetAsync(vin, cancellationToken).ConfigureAwait(false);
        var history = await snapshots.GetEnergyHistoryAsync(vin, analysisFrom, cancellationToken).ConfigureAwait(false);
        var tripList = await trips.QueryAllAsync(vin, periodFrom, now, cancellationToken).ConfigureAwait(false);
        var readings = await energy
            .GetMeterReadingsAsync(vin, analysisFrom.AddDays(-2), now, cancellationToken)
            .ConfigureAwait(false);
        var temperatures = await energy
            .GetAmbientTemperaturesAsync(vin, analysisFrom.AddDays(-2), now, cancellationToken)
            .ConfigureAwait(false);
        var overrides = await energy.GetSessionOverridesAsync(cancellationToken).ConfigureAwait(false);

        var detected = EvEnergy.DetectSessions(vin, history, parameters, readings, overrides, now);
        await energy.ReplaceSessionsAsync(vin, analysisFrom, detected, cancellationToken).ConfigureAwait(false);

        var allSessions = await energy
            .GetSessionsAsync(vin, analysisFrom.AddDays(-2), now, 2000, cancellationToken)
            .ConfigureAwait(false);

        var derived = EvEnergy.EstimateTripEnergy(
            vin,
            tripList,
            history,
            parameters,
            fallbackKwhPer100Km: parameters.ReferenceKwhPer100Km ?? EvEnergy.DefaultConsumptionKwhPer100Km,
            now: now);
        await energy.UpsertTripEnergyAsync(derived, cancellationToken).ConfigureAwait(false);

        var periodSessions = allSessions.Where(session => session.StartedUtc >= periodFrom).ToList();
        var periodEnergy = derived.Where(record => record.StartedUtc >= periodFrom).ToList();
        var decorated = Decorate(tripList, periodEnergy);
        var budget = EvEnergy.BuildBudget(
            history.Where(snapshot => snapshot.CapturedUtc >= periodFrom),
            periodEnergy,
            parameters.BatteryCapacityKwh,
            periodSessions);

        var fullRange = EvEnergy.EstimateFullRangeKm(history, now);

        return new EvReport(
            Vin: vin,
            FromUtc: periodFrom,
            ToUtc: now,
            Parameters: parameters,
            Summary: EvEnergy.Summarise(periodSessions, periodEnergy, budget, fullRange, now),
            Sessions: periodSessions,
            TripEnergy: periodEnergy,
            Trips: decorated,
            Budget: budget,
            TemperatureBuckets: EvEnergy.ByTemperature(decorated, periodEnergy, temperatures),
            SpeedBuckets: EvEnergy.BySpeed(decorated, periodEnergy),
            Daily: EvEnergy.BuildDaily(periodEnergy, periodSessions, periodFrom, now),
            BatteryHealth: EvEnergy.EstimateFullRangeTrend(history, now));
    }

    private static IReadOnlyList<TripRecord> Decorate(
        IReadOnlyList<TripRecord> trips,
        IReadOnlyList<TripEnergyRecord> derived)
    {
        var byTrip = derived
            .GroupBy(record => record.TripId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        return trips
            .Select(trip => byTrip.TryGetValue(trip.TripId, out var energy)
                ? trip with { EnergyKwh = energy.EnergyKwh }
                : trip)
            .ToList();
    }

    /// <summary>Charging curve for one session (SOC + power per snapshot), or empty when unknown.</summary>
    public async Task<IReadOnlyList<ChargingCurvePoint>> GetSessionCurveAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        var session = await energy.GetSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return [];
        }

        var from = session.StartedUtc.AddMinutes(-10);
        var to = (session.EndedUtc ?? DateTimeOffset.UtcNow).AddMinutes(10);
        var history = await snapshots
            .GetRangeAsync(session.Vin, from, to, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var parameters = await settings.GetAsync(session.Vin, cancellationToken).ConfigureAwait(false);

        return EvEnergy.BuildPowerCurve(history, parameters.BatteryCapacityKwh);
    }

    /// <summary>Stores a manual kWh reading for a session; zero clears the override again.</summary>
    public async Task SetSessionMeterAsync(
        string sessionId,
        double meterKwh,
        CancellationToken cancellationToken = default)
    {
        var session = await energy.GetSessionAsync(sessionId, cancellationToken).ConfigureAwait(false)
                      ?? throw new InvalidOperationException($"Charging session {sessionId} does not exist.");

        if (meterKwh <= 0)
        {
            await energy.ClearSessionOverrideAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await energy
                .SetSessionOverrideAsync(
                    sessionId,
                    session.Vin,
                    Math.Round(meterKwh, 2),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        Invalidate(session.Vin);
    }

    /// <summary>Records a cumulative charger counter reading (MQTT input or API).</summary>
    public async Task AddMeterReadingAsync(
        string vin,
        double kwh,
        string source = "charger",
        CancellationToken cancellationToken = default)
    {
        if (kwh < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(kwh), "A meter reading cannot be negative.");
        }

        var moment = DateTimeOffset.UtcNow;
        var id = $"{vin}:{source}:{moment.ToUnixTimeSeconds()}";
        await energy
            .AddMeterReadingAsync(
                new MeterReadingRecord(id, vin, source, Math.Round(kwh, 3), moment),
                cancellationToken)
            .ConfigureAwait(false);

        Invalidate(vin);
    }

    /// <summary>Records an ambient temperature reading from MQTT, the JSON API or the weather probe.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="temperatureC">Air temperature in degrees Celsius.</param>
    /// <param name="source">Origin of the reading; it becomes part of the row id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task AddAmbientTemperatureAsync(
        string vin,
        double temperatureC,
        string source = "ambient",
        CancellationToken cancellationToken = default)
    {
        if (temperatureC is < -60 or > 60)
        {
            throw new ArgumentOutOfRangeException(nameof(temperatureC), "Temperature must be between -60 and 60 °C.");
        }

        var origin = string.IsNullOrWhiteSpace(source) ? "ambient" : source.Trim();
        var moment = DateTimeOffset.UtcNow;
        var id = $"{vin}:{origin}:{moment.ToUnixTimeSeconds()}";
        await energy
            .AddAmbientTemperatureAsync(
                new AmbientTemperatureRecord(id, vin, Math.Round(temperatureC, 1), moment),
                cancellationToken)
            .ConfigureAwait(false);

        Invalidate(vin);
    }
}
