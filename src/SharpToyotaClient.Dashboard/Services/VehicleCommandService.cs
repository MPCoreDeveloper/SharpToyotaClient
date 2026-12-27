using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>The remote commands the dashboard can send to a vehicle.</summary>
public enum VehicleCommand
{
    /// <summary>Lock all doors.</summary>
    Lock,

    /// <summary>Unlock all doors.</summary>
    Unlock,

    /// <summary>Start climate control with the car's saved settings.</summary>
    ClimateStart,

    /// <summary>Stop climate control.</summary>
    ClimateStop,

    /// <summary>Start charging immediately.</summary>
    ChargeNow,
}

/// <summary>Outcome of a remote command request.</summary>
/// <param name="Status">ok, disabled, rejected or failed.</param>
/// <param name="Message">Message for the user (never contains credentials).</param>
public sealed record CommandOutcome(string Status, string Message)
{
    /// <summary>A successful command.</summary>
    public static CommandOutcome Ok(string message) => new("ok", message);

    /// <summary>Remote control is disabled by configuration.</summary>
    public static CommandOutcome Disabled() =>
        new("disabled", "Remote commands are disabled (ENABLE_REMOTE_COMMANDS=false).");

    /// <summary>The command did not succeed.</summary>
    public static CommandOutcome Failed(string message) => new("failed", message);
}

/// <summary>
/// Sends remote vehicle commands, guarded by the <see cref="DashboardOptions.EnableRemoteCommands"/>
/// opt-in, and records every attempt in the sync log.
/// </summary>
public sealed class VehicleCommandService(
    ToyotaSession session,
    SyncCoordinator coordinator,
    SyncRunRepository syncRuns,
    IOptions<DashboardOptions> options,
    ILogger<VehicleCommandService> logger)
{
    /// <summary>True when remote commands are enabled.</summary>
    public bool IsEnabled => options.Value.EnableRemoteCommands;

    /// <summary>Executes one command and refreshes the stored snapshot afterwards.</summary>
    public async Task<CommandOutcome> ExecuteAsync(
        string vin,
        VehicleCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
        {
            return CommandOutcome.Disabled();
        }

        var started = DateTimeOffset.UtcNow;

        try
        {
            switch (command)
            {
                case VehicleCommand.Lock:
                    await session.ExecuteAsync((client, ct) => client.SendRemoteCommandAsync(vin, RemoteCommandType.DoorLock, ct), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case VehicleCommand.Unlock:
                    await session.ExecuteAsync((client, ct) => client.SendRemoteCommandAsync(vin, RemoteCommandType.DoorUnlock, ct), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case VehicleCommand.ClimateStart:
                    await session.ExecuteAsync((client, ct) => client.StartClimateControlAsync(vin, ct), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case VehicleCommand.ClimateStop:
                    await session.ExecuteAsync((client, ct) => client.StopClimateControlAsync(vin, ct), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case VehicleCommand.ChargeNow:
                    await session.ExecuteAsync(
                        (client, ct) => client.SendChargingCommandAsync(vin, ElectricChargeCommandType.ChargeNow, null, ct),
                        cancellationToken).ConfigureAwait(false);
                    break;

                default:
                    return CommandOutcome.Failed($"Unknown command '{command}'.");
            }

            await RecordAsync(vin, command, started, "success", null).ConfigureAwait(false);

            // Refresh the cache so the UI and Home Assistant show the new state.
            try
            {
                await coordinator.RefreshVehicleAsync(vin, wake: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogInformation(ex, "Post-command refresh for {Vin} failed", vin);
            }

            return CommandOutcome.Ok($"{command} was sent to the vehicle.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Remote command {Command} for {Vin} failed", command, vin);
            await RecordAsync(vin, command, started, "failed", ex.Message).ConfigureAwait(false);
            return CommandOutcome.Failed(ex.Message);
        }
    }

    private Task RecordAsync(
        string vin,
        VehicleCommand command,
        DateTimeOffset started,
        string outcome,
        string? message) =>
        syncRuns.AddAsync(new SyncRunRecord(
            Id: SnapshotId.New(),
            Kind: "command",
            Vin: vin,
            StartedUtc: started,
            FinishedUtc: DateTimeOffset.UtcNow,
            Outcome: outcome,
            Message: message is null ? command.ToString() : $"{command}: {message}"));
}
