using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Orchestrates one synchronisation cycle: read the account's vehicles, fetch status for each of
/// them, store snapshots, sync trips and prune old rows.
/// </summary>
/// <remarks>
/// The coordinator is a singleton shared by the background worker (periodic cycles) and the web UI
/// (manual refresh). Cycles are serialised so a manual refresh never overlaps the timer, and every
/// failure is recorded in <c>sync_runs</c> without dropping previously stored data.
/// </remarks>
public sealed class SyncCoordinator(
    ToyotaSession session,
    DashboardDatabase database,
    VehicleRepository vehicles,
    SnapshotRepository snapshots,
    TripRepository trips,
    SyncRunRepository syncRuns,
    SettingsRepository settings,
    EnergyRepository energy,
    EvAnalyticsService analytics,
    IOptions<DashboardOptions> options,
    ILogger<SyncCoordinator> logger)
{
    private readonly SemaphoreSlim _cycleGate = new(1, 1);
    private DateTimeOffset? _lastTripSyncUtc;

    /// <summary>Raised when a cycle starts fetching from Toyota, so the UI can show progress.</summary>
    public event Action? CycleStarted;

    /// <summary>Raised after every cycle so the UI and the MQTT publisher can react.</summary>
    public event Action<SyncResult>? CycleCompleted;

    /// <summary>The result of the most recent cycle, or <see langword="null"/>.</summary>
    public SyncResult? LastResult { get; private set; }

    /// <summary>True while a cycle is running.</summary>
    public bool IsRunning => _cycleGate.CurrentCount == 0;

    /// <summary>Runs a full cycle for every vehicle on the account.</summary>
    public async Task<SyncResult> RunCycleAsync(
        string trigger = "sync",
        CancellationToken cancellationToken = default)
    {
        if (!await _cycleGate.WaitAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false))
        {
            return LastResult ?? new SyncResult(0, 0, 0, true, "A sync cycle is already running.", DateTimeOffset.UtcNow);
        }

        var started = DateTimeOffset.UtcNow;
        var runId = SnapshotId.New(started);
        var syncedVehicles = 0;
        var storedSnapshots = 0;
        var upsertedTrips = 0;
        string? failure = null;

        try
        {
            if (database.IsLocked)
            {
                failure = "The database is locked. Enter the master password on /unlock to continue.";
                return Complete();
            }

            if (!await session.IsConfiguredAsync(cancellationToken).ConfigureAwait(false))
            {
                failure = "Toyota credentials are not configured. Save them in Settings or set TOYOTA_USERNAME/TOYOTA_PASSWORD.";
                return Complete();
            }

            CycleStarted?.Invoke();
            var accountVehicles = await session
                .ExecuteAsync((client, ct) => client.GetVehiclesAsync(ct), cancellationToken)
                .ConfigureAwait(false);

            var list = accountVehicles?.Payload?.Where(vehicle => !string.IsNullOrWhiteSpace(vehicle.Vin)).ToList() ?? [];
            if (list.Count == 0)
            {
                failure = "The Toyota account returned no vehicles.";
                return Complete();
            }

            var now = DateTimeOffset.UtcNow;
            foreach (var vehicle in list)
            {
                var vin = vehicle.Vin!;
                await vehicles.UpsertAsync(MapVehicle(vehicle, now), cancellationToken).ConfigureAwait(false);

                var (stored, error) = await SyncVehicleAsync(vin, trigger, cancellationToken).ConfigureAwait(false);
                storedSnapshots += stored;
                syncedVehicles++;

                if (error is not null)
                {
                    failure = error;
                }

                upsertedTrips += await SyncTripsIfDueAsync(vin, cancellationToken).ConfigureAwait(false);
                await analytics.RefreshAsync(vin, cancellationToken).ConfigureAwait(false);
            }

            var pruned = await PruneIfDueAsync(cancellationToken).ConfigureAwait(false);
            if (pruned > 0)
            {
                logger.LogInformation("Retention pruned {Count} snapshot(s)", pruned);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            failure = "Cancelled";
        }
        catch (Exception ex)
        {
            failure = ex.Message;
            logger.LogWarning(ex, "Sync cycle failed");
        }
        finally
        {
            _cycleGate.Release();
        }

        return Complete();

        SyncResult Complete()
        {
            var finished = DateTimeOffset.UtcNow;
            var result = new SyncResult(
                VehiclesSynced: syncedVehicles,
                SnapshotsStored: storedSnapshots,
                TripsUpserted: upsertedTrips,
                Succeeded: failure is null,
                Message: failure,
                CompletedUtc: finished);

            LastResult = result;
            _ = RecordRunAsync(runId, trigger, started, finished, result);
            CycleCompleted?.Invoke(result);

            logger.LogInformation(
                "Sync cycle ({Trigger}) finished: {Vehicles} vehicle(s), {Snapshots} snapshot(s), {Trips} trip(s), success={Success}",
                trigger, syncedVehicles, storedSnapshots, upsertedTrips, failure is null);

            return result;
        }
    }

    /// <summary>Refreshes one vehicle immediately (used by the UI refresh button and the MQTT button).</summary>
    public async Task<SnapshotRecord?> RefreshVehicleAsync(
        string vin,
        bool wake,
        CancellationToken cancellationToken = default)
    {
        var trigger = wake ? "manual-wake" : "manual";
        var started = DateTimeOffset.UtcNow;
        var (stored, error) = await SyncVehicleAsync(vin, trigger, cancellationToken).ConfigureAwait(false);

        if (stored == 0 && error is not null)
        {
            throw new InvalidOperationException(error);
        }

        await analytics.RefreshAsync(vin, cancellationToken).ConfigureAwait(false);

        await RecordRunAsync(
            SnapshotId.New(),
            trigger,
            started,
            DateTimeOffset.UtcNow,
            new SyncResult(1, stored, 0, true, null, DateTimeOffset.UtcNow)).ConfigureAwait(false);

        return await snapshots.GetLatestAsync(vin, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Syncs trips for one vehicle over the configured lookback window.</summary>
    public async Task<int> SyncTripsAsync(string vin, CancellationToken cancellationToken = default)
    {
        var lookback = Math.Clamp(options.Value.TripLookbackDays, 1, 120);
        var to = DateOnly.FromDateTime(DateTime.UtcNow);
        var from = to.AddDays(-lookback);

        var response = await session
            .ExecuteAsync((client, ct) => client.GetTripsAsync(
                vin,
                from,
                to,
                new TripQueryOptions { Route = true, Summary = true },
                ct), cancellationToken)
            .ConfigureAwait(false);

        var records = TripMapper.Map(vin, response);
        var written = await trips.UpsertManyAsync(vin, records, cancellationToken).ConfigureAwait(false);

        if (written > 0)
        {
            _lastTripSyncUtc = DateTimeOffset.UtcNow;
            await settings.SetAsync(SettingKeys.LastTripSyncUtc, _lastTripSyncUtc.Value.ToDb(), cancellationToken)
                .ConfigureAwait(false);
        }

        return written;
    }

    private async Task<(int Stored, string? Error)> SyncVehicleAsync(
        string vin,
        string trigger,
        CancellationToken cancellationToken)
    {
        try
        {
            if (trigger.Contains("wake", StringComparison.OrdinalIgnoreCase))
            {
                await TryAsync(() => session.ExecuteAsync(
                    (client, ct) => client.RefreshRemoteStatusAsync(vin, ct), cancellationToken)).ConfigureAwait(false);
            }

            var electric = await TryAsync(() => session.ExecuteAsync(
                (client, ct) => client.GetElectricAsync(vin, ct), cancellationToken)).ConfigureAwait(false);

            var telemetry = await TryAsync(() => session.ExecuteAsync(
                (client, ct) => client.GetTelemetryStatusAsync(vin, ct), cancellationToken)).ConfigureAwait(false);

            var location = await TryAsync(() => session.ExecuteAsync(
                (client, ct) => client.GetLocationAsync(vin, ct), cancellationToken)).ConfigureAwait(false);

            var status = await TryAsync(() => session.ExecuteAsync(
                (client, ct) => client.GetRemoteStatusAsync(vin, ct), cancellationToken)).ConfigureAwait(false);

            var climate = await TryAsync(() => session.ExecuteAsync(
                (client, ct) => client.GetClimateStatusAsync(vin, ct), cancellationToken)).ConfigureAwait(false);

            var source = trigger.StartsWith("manual", StringComparison.OrdinalIgnoreCase) ? "manual" : "sync";
            var snapshot = SnapshotMapper.Map(vin, electric, telemetry, location, status, climate, source);

            if (!snapshot.HasData)
            {
                return (0, "The Toyota API returned no usable values for this vehicle.");
            }

            await snapshots.AddAsync(snapshot, cancellationToken).ConfigureAwait(false);
            await settings.SetAsync(SettingKeys.LastStatusSyncUtc, DateTimeOffset.UtcNow.ToDb(), cancellationToken)
                .ConfigureAwait(false);

            return (1, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Sync for vehicle {Vin} failed", vin);
            return (0, ex.Message);
        }
    }

    private async Task<int> SyncTripsIfDueAsync(string vin, CancellationToken cancellationToken)
    {
        _lastTripSyncUtc ??= await settings.GetDateAsync(SettingKeys.LastTripSyncUtc, cancellationToken)
            .ConfigureAwait(false);

        var due = _lastTripSyncUtc is null ||
                  DateTimeOffset.UtcNow - _lastTripSyncUtc.Value > TimeSpan.FromHours(6);

        if (!due)
        {
            return 0;
        }

        try
        {
            return await SyncTripsAsync(vin, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Trip sync for {Vin} failed", vin);
            return 0;
        }
    }

    private async Task<int> PruneIfDueAsync(CancellationToken cancellationToken)
    {
        var retentionDays = Math.Clamp(options.Value.SnapshotRetentionDays, 7, 3650);

        try
        {
            var pruned = await snapshots
                .PruneAsync(DateTimeOffset.UtcNow.AddDays(-retentionDays), cancellationToken)
                .ConfigureAwait(false);

            await energy
                .PruneAsync(DateTimeOffset.UtcNow.AddDays(-retentionDays), cancellationToken)
                .ConfigureAwait(false);

            return pruned;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Retention prune failed");
            return 0;
        }
    }

    private async Task RecordRunAsync(
        string runId,
        string kind,
        DateTimeOffset started,
        DateTimeOffset finished,
        SyncResult result)
    {
        try
        {
            await syncRuns.AddAsync(new SyncRunRecord(
                Id: runId,
                Kind: kind,
                Vin: null,
                StartedUtc: started,
                FinishedUtc: finished,
                Outcome: result.Succeeded ? "success" : "failed",
                Message: result.Message)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not record sync run {RunId}", runId);
        }
    }

    private async Task<T?> TryAsync<T>(Func<Task<T?>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Optional Toyota call failed: {Message}", ex.Message);
            return default;
        }
    }

    private static VehicleRecord MapVehicle(Vehicle vehicle, DateTimeOffset now)
    {
        var year = int.TryParse(vehicle.ModelYear, out var parsedYear) ? parsedYear : (int?)null;
        var capabilities = vehicle.RemoteServiceCapabilities;
        var extended = vehicle.ExtendedCapabilities;

        return new VehicleRecord(
            Vin: vehicle.Vin ?? string.Empty,
            Nickname: vehicle.NickName,
            Model: vehicle.DisplayModelDescription ?? vehicle.ModelDescription ?? vehicle.ModelName,
            Year: year,
            IsElectric: vehicle.EvVehicle,
            // The bZ4X (and other DCM24 cars) report remoteServiceCapabilities all false while
            // extendedCapabilities carry the truth, so accept either block as the advertisement.
            SupportsClimate: capabilities?.AcsettingEnabled == true || extended?.ClimateCapable == true,
            SupportsRemoteLock: capabilities?.DlockUnlockCapable == true || extended?.DoorLockUnlockCapable == true,
            FirstSeenUtc: now,
            LastSeenUtc: now);
    }
}
