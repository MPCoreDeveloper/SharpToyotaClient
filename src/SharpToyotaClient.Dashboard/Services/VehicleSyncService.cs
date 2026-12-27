using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Runs the synchronisation cycle on a timer for the lifetime of the container, and records the
/// outcome of every cycle.
/// </summary>
/// <remarks>
/// The first cycle starts a few seconds after boot so the web UI is available immediately, even when
/// Toyota is slow or unreachable. A failing cycle never stops the loop: the worker backs off to the
/// normal interval and tries again.
/// </remarks>
public sealed class VehicleSyncService(
    SyncCoordinator coordinator,
    SettingsRepository settings,
    IOptions<DashboardOptions> options,
    ILogger<VehicleSyncService> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(StartupDelay, stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await coordinator.RunCycleAsync("scheduler", stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Scheduled sync cycle failed; retrying at the next interval");
            }

            var interval = await ResolveIntervalAsync(stoppingToken).ConfigureAwait(false);
            logger.LogDebug("Next sync cycle in {Minutes} minute(s)", interval.TotalMinutes);

            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<TimeSpan> ResolveIntervalAsync(CancellationToken cancellationToken)
    {
        string? overrideValue = null;

        try
        {
            overrideValue = await settings.GetAsync(SettingKeys.PollIntervalMinutes, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DatabaseLockedException or InvalidOperationException)
        {
            // Locked database: fall back to the configured interval until the user unlocks.
        }

        var minutes = int.TryParse(overrideValue, out var parsed)
            ? parsed
            : options.Value.SyncIntervalMinutes;

        return TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 1440));
    }
}
