using System.Globalization;
using System.Threading.Channels;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.HomeAssistant;

/// <summary>
/// Publishes Home Assistant MQTT discovery, availability and state topics, and turns inbound
/// command topics back into Toyota API calls.
/// </summary>
/// <remarks>
/// The publisher always runs: when no broker is configured it idles, and it starts publishing as soon as
/// the operator saves MQTT settings in the dashboard (no restart needed). It reacts to
/// <see cref="SyncCoordinator.CycleCompleted"/> instead of polling the database, so Home Assistant sees
/// the same values as the web UI. An inbound <c>input</c> topic (ambient temperature, charger counter or
/// price) also triggers a republish, because it changes stored data between two sync cycles. Discovery is
/// published once per vehicle and again when a new vehicle appears.
/// </remarks>
public sealed class HomeAssistantPublisher(
    MqttConnection connection,
    MqttSettingsProvider settings,
    SettingsRepository appSettings,
    SyncCoordinator coordinator,
    VehicleRepository vehicles,
    SnapshotRepository snapshots,
    EnergyRepository energyReadings,
    EvAnalyticsService analytics,
    VehicleCommandService commands,
    ILogger<HomeAssistantPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan IdleTick = TimeSpan.FromSeconds(15);
    private readonly Channel<SyncResult> _signals = Channel.CreateBounded<SyncResult>(4);
    private readonly HashSet<string> _discovered = new(StringComparer.OrdinalIgnoreCase);
    private long _subscribedGeneration = -1;
    private bool _announcedOnline;
    private volatile bool _stateRefreshRequested;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        coordinator.CycleCompleted += OnCycleCompleted;
        await Task.Delay(InitialDelay, stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Home Assistant publishing tick failed");
            }

            try
            {
                await Task.WhenAny(
                    _signals.Reader.WaitToReadAsync(stoppingToken).AsTask(),
                    Task.Delay(IdleTick, stoppingToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        coordinator.CycleCompleted -= OnCycleCompleted;

        try
        {
            var mqtt = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
            if (mqtt.IsConfigured)
            {
                await connection.PublishOfflineAsync(mqtt.BaseTopic, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Publishing offline availability failed");
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        var mqtt = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        if (!mqtt.IsConfigured)
        {
            return;
        }

        var connected = await connection.EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        if (!connected)
        {
            return;
        }

        if (_subscribedGeneration != connection.ConnectionGeneration)
        {
            await SubscribeAsync(mqtt, cancellationToken).ConfigureAwait(false);
            if (connection.Status == "connected")
            {
                _subscribedGeneration = connection.ConnectionGeneration;
            }
        }

        var hasSignal = _signals.Reader.TryRead(out _);

        // An inbound input topic (ambient temperature, charger counter, price) changed stored data
        // outside a sync cycle, so republish even though no CycleCompleted arrived.
        if (_stateRefreshRequested)
        {
            _stateRefreshRequested = false;
            hasSignal = true;
        }

        if (!_announcedOnline)
        {
            await connection.PublishAsync(
                HomeAssistantDiscovery.AvailabilityTopic(mqtt),
                HomeAssistantDiscovery.AvailabilityPayload(true),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            _announcedOnline = true;
            hasSignal = true;
        }

        if (!hasSignal)
        {
            return;
        }

        await PublishDiscoveryAsync(mqtt, cancellationToken).ConfigureAwait(false);
        await PublishStatesAsync(mqtt, cancellationToken).ConfigureAwait(false);
    }

    private void OnCycleCompleted(SyncResult result)
    {
        // Bounded channel: dropping a signal is harmless, the next cycle republishes state anyway.
        _signals.Writer.TryWrite(result);
    }

    private async Task PublishDiscoveryAsync(MqttOptions mqtt, CancellationToken cancellationToken)
    {
        var version = typeof(HomeAssistantPublisher).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var vehicleList = await vehicles.GetAllAsync(cancellationToken).ConfigureAwait(false);

        foreach (var vehicle in vehicleList)
        {
            if (!_discovered.Add(vehicle.Vin))
            {
                continue;
            }

            var entities = HomeAssistantDiscovery.BuildEntities(
                vehicle,
                mqtt,
                version,
                includeCommands: commands.IsEnabled);

            foreach (var entity in entities)
            {
                await connection.PublishAsync(entity.Topic, entity.Payload, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            logger.LogInformation(
                "Published {Count} Home Assistant entities for {Vehicle}",
                entities.Count, vehicle.Vin);
        }
    }

    private async Task PublishStatesAsync(MqttOptions mqtt, CancellationToken cancellationToken)
    {
        var latest = await snapshots.GetLatestForAllAsync(cancellationToken).ConfigureAwait(false);
        var vehicleList = await vehicles.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var byVin = vehicleList.ToDictionary(vehicle => vehicle.Vin, StringComparer.OrdinalIgnoreCase);

        foreach (var snapshot in latest.Values)
        {
            EnergySummary? energy = null;
            try
            {
                energy = await analytics.GetSummaryAsync(snapshot.Vin, 30, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Energy summary for {Vin} unavailable while publishing", snapshot.Vin);
            }

            AmbientTemperatureRecord? ambient = null;
            try
            {
                ambient = await energyReadings
                    .GetLatestAmbientTemperatureAsync(snapshot.Vin, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Outside temperature for {Vin} unavailable while publishing", snapshot.Vin);
            }

            var messages = HomeAssistantDiscovery.BuildStateMessages(snapshot, mqtt, energy, ambient);
            foreach (var (topic, payload) in messages)
            {
                await connection.PublishAsync(topic, payload, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            // Full JSON dump: one retained topic with everything, for templates and Node-RED.
            byVin.TryGetValue(snapshot.Vin, out var vehicle);
            await connection.PublishAsync(
                HomeAssistantDiscovery.StateDumpTopic(mqtt, snapshot.Vin),
                HomeAssistantDiscovery.BuildStateDump(snapshot, energy, vehicle, ambient),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SubscribeAsync(MqttOptions mqtt, CancellationToken cancellationToken)
    {
        var topics = new List<string>
        {
            $"{mqtt.BaseTopic}/+/input/ambient_temperature",
            $"{mqtt.BaseTopic}/+/input/charger_energy",
            $"{mqtt.BaseTopic}/+/input/electricity_price",
        };

        if (commands.IsEnabled)
        {
            topics.Add($"{mqtt.BaseTopic}/+/lock/set");
            topics.Add($"{mqtt.BaseTopic}/+/switch/climate/set");
            topics.Add($"{mqtt.BaseTopic}/+/button/refresh/set");
        }

        await connection.SubscribeAsync(topics, HandleMessageAsync, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleMessageAsync(string topic, string payload)
    {
        if (await TryHandleInputAsync(topic, payload).ConfigureAwait(false))
        {
            return;
        }

        if (!TryParseCommand(topic, out var vin, out var command) || command is null)
        {
            logger.LogDebug("Ignoring MQTT message on {Topic}", topic);
            return;
        }

        logger.LogInformation("MQTT command {Command} for {Vin}", command, vin);
        var outcome = await commands.ExecuteAsync(vin, command.Value).ConfigureAwait(false);
        if (outcome.Status != "ok")
        {
            logger.LogWarning("MQTT command {Command} for {Vin} failed: {Message}", command, vin, outcome.Message);
        }
    }

    /// <summary>
    /// Handles the data-input topics (<c>&lt;base&gt;/&lt;vin&gt;/input/…</c>). They let Home
    /// Assistant feed a wallbox energy counter, an outdoor temperature or the electricity price
    /// into the energy engine without giving the dashboard a second integration.
    /// </summary>
    private async Task<bool> TryHandleInputAsync(string topic, string payload)
    {
        var parts = topic.Split('/');
        if (parts.Length != 4 || !parts[2].Equals("input", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var vin = parts[1];
        var kind = parts[3].ToLowerInvariant();

        if (!double.TryParse(payload, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            logger.LogWarning("Ignoring non-numeric MQTT input on {Topic}: {Payload}", topic, payload);
            return true;
        }

        try
        {
            switch (kind)
            {
                case "charger_energy":
                    await analytics.AddMeterReadingAsync(vin, value).ConfigureAwait(false);
                    logger.LogInformation("Charger counter for {Vin}: {Kwh} kWh", vin, value);
                    break;
                case "ambient_temperature":
                    await analytics.AddAmbientTemperatureAsync(vin, value).ConfigureAwait(false);
                    break;
                case "electricity_price":
                    await appSettings
                        .SetAsync(EvSettingsProvider.PriceKey, value.ToString("0.####", CultureInfo.InvariantCulture))
                        .ConfigureAwait(false);
                    logger.LogInformation("Electricity price updated to {Price} per kWh", value);
                    break;
                default:
                    logger.LogDebug("Unknown MQTT input topic {Topic}", topic);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "MQTT input on {Topic} failed", topic);
        }

        _stateRefreshRequested = true;
        return true;
    }

    private bool TryParseCommand(string topic, out string vin, out VehicleCommand? command)
    {
        vin = string.Empty;
        command = null;

        var parts = topic.Split('/');
        if (parts.Length < 4)
        {
            return false;
        }

        vin = parts[1];
        var suffix = string.Join('/', parts.Skip(2));
        var value = (parts.Length >= 5 ? parts[^1] : string.Empty).Trim();

        if (suffix.Equals("button/refresh/set", StringComparison.OrdinalIgnoreCase))
        {
            _ = RefreshAsync(vin);
            return false;
        }

        command = suffix.ToLowerInvariant() switch
        {
            "lock/set" => value.Equals("LOCK", StringComparison.OrdinalIgnoreCase) ? VehicleCommand.Lock : VehicleCommand.Unlock,
            "switch/climate/set" => value.Equals("ON", StringComparison.OrdinalIgnoreCase) ? VehicleCommand.ClimateStart : VehicleCommand.ClimateStop,
            _ => null,
        };

        return command is not null;
    }

    private async Task RefreshAsync(string vin)
    {
        try
        {
            await coordinator.RefreshVehicleAsync(vin, wake: false).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "MQTT refresh for {Vin} failed", vin);
        }
    }
}
