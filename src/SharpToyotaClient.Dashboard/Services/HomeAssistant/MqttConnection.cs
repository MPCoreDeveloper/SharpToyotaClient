using System.Buffers;
using MQTTnet;
using MQTTnet.Protocol;

namespace SharpToyotaClient.Dashboard.Services.HomeAssistant;

/// <summary>
/// Owns the MQTTnet client: connect, reconnect, retained publishing and command subscriptions.
/// </summary>
/// <remarks>
/// <para>
/// Settings come from <see cref="MqttSettingsProvider"/>, so changes saved in the dashboard are picked up
/// without a restart: the connection compares a fingerprint and drops/recreates the client when the
/// broker, credentials, client id or TLS mode changed.
/// </para>
/// <para>
/// All MQTTnet types are confined to this class. Errors never bubble into the sync worker: publishing
/// returns <see langword="false"/> and the next attempt retries after a short backoff.
/// </para>
/// </remarks>
public sealed class MqttConnection(
    MqttSettingsProvider settings,
    ILogger<MqttConnection> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IMqttClient? _client;
    private Func<string, string, Task>? _messageHandler;
    private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;
    private string? _fingerprint;

    /// <summary>Connection status for diagnostics: disabled, connected, disconnected or error.</summary>
    public string Status { get; private set; } = "disabled";

    /// <summary>
    /// Increments on every successful connect. Consumers keep their subscriptions next to a generation
    /// instead of a bool, so a broker/credential change that recreates the client re-subscribes.
    /// </summary>
    public long ConnectionGeneration { get; private set; }

    /// <summary>True when a broker is configured (dashboard or configuration).</summary>
    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default) =>
        (await settings.GetAsync(cancellationToken).ConfigureAwait(false)).IsConfigured;

    /// <summary>Connects (or reconnects) when needed.</summary>
    public async Task<bool> EnsureConnectedAsync(CancellationToken cancellationToken = default)
    {
        var current = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        if (!current.IsConfigured)
        {
            await DisconnectClientAsync().ConfigureAwait(false);
            Status = "disabled";
            return false;
        }

        var fingerprint = Fingerprint(current);
        if (_client?.IsConnected == true && string.Equals(_fingerprint, fingerprint, StringComparison.Ordinal))
        {
            Status = "connected";
            return true;
        }

        // Do not hammer an unreachable broker: retry at most every 15 seconds.
        if (DateTimeOffset.UtcNow - _lastAttempt < TimeSpan.FromSeconds(15))
        {
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _lastAttempt = DateTimeOffset.UtcNow;

            if (!string.Equals(_fingerprint, fingerprint, StringComparison.Ordinal))
            {
                await DisconnectClientAsync().ConfigureAwait(false);
                _fingerprint = fingerprint;
            }

            _client ??= CreateClient();

            var builder = new MqttClientOptionsBuilder()
                .WithTcpServer(current.Host, current.Port)
                .WithClientId(current.ClientId)
                .WithCleanSession(false)
                .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
                .WithTimeout(TimeSpan.FromSeconds(10))
                .WithWillTopic($"{current.BaseTopic}/bridge/availability")
                .WithWillPayload("offline")
                .WithWillRetain();

            if (!string.IsNullOrWhiteSpace(current.Username))
            {
                builder = builder.WithCredentials(current.Username, current.Password);
            }

            if (current.UseTls)
            {
                builder = builder.WithTlsOptions(tls => tls.UseTls());
            }

            await _client.ConnectAsync(builder.Build(), cancellationToken).ConfigureAwait(false);
            ConnectionGeneration++;
            Status = "connected";
            logger.LogInformation("MQTT connected to {Host}:{Port}", current.Host, current.Port);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = "error";
            logger.LogWarning(ex, "MQTT connect failed; will retry");
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Publishes a retained message; returns <see langword="false"/> when the broker is unavailable.</summary>
    public async Task<bool> PublishAsync(
        string topic,
        string payload,
        bool retain = true,
        CancellationToken cancellationToken = default)
    {
        if (!await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false) || _client is null)
        {
            return false;
        }

        try
        {
            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(payload)
                .WithRetainFlag(retain)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build();

            await _client.PublishAsync(message, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = "error";
            logger.LogWarning(ex, "MQTT publish to {Topic} failed", topic);
            return false;
        }
    }

    /// <summary>Subscribes to command topics; the handler receives (topic, payload).</summary>
    public async Task SubscribeAsync(
        IReadOnlyCollection<string> topics,
        Func<string, string, Task> handler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topics);
        ArgumentNullException.ThrowIfNull(handler);

        _messageHandler = handler;

        if (topics.Count == 0 ||
            !await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false) ||
            _client is null)
        {
            return;
        }

        var builder = new MqttClientSubscribeOptionsBuilder();
        foreach (var topic in topics)
        {
            builder = builder.WithTopicFilter(topic);
        }

        await _client.SubscribeAsync(builder.Build(), cancellationToken).ConfigureAwait(false);
        logger.LogInformation("MQTT subscribed to {Count} command topic(s)", topics.Count);
    }

    /// <summary>Publishes the bridge availability and disconnects (used on graceful shutdown).</summary>
    public async Task PublishOfflineAsync(string baseTopic, CancellationToken cancellationToken = default)
    {
        if (_client?.IsConnected != true)
        {
            return;
        }

        await PublishAsync(
            $"{baseTopic}/bridge/availability",
            HomeAssistantDiscovery.AvailabilityPayload(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisconnectClientAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private async Task DisconnectClientAsync()
    {
        var client = _client;
        _client = null;

        if (client is null)
        {
            return;
        }

        try
        {
            if (client.IsConnected)
            {
                await client.DisconnectAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "MQTT disconnect failed");
        }
        finally
        {
            client.Dispose();
        }
    }

    private IMqttClient CreateClient()
    {
        var factory = new MqttClientFactory();
        var client = factory.CreateMqttClient();

        client.ApplicationMessageReceivedAsync += async args =>
        {
            if (_messageHandler is null)
            {
                return;
            }

            var payload = args.ApplicationMessage.Payload is { Length: > 0 } buffer
                ? System.Text.Encoding.UTF8.GetString(buffer.ToArray())
                : string.Empty;

            await _messageHandler(args.ApplicationMessage.Topic, payload).ConfigureAwait(false);
        };

        client.DisconnectedAsync += args =>
        {
            Status = "disconnected";
            logger.LogInformation("MQTT disconnected ({Reason})", args.Reason);
            return Task.CompletedTask;
        };

        return client;
    }

    private static string Fingerprint(MqttOptions options) =>
        string.Join(
            '\u001f',
            options.Host,
            options.Port.ToString(),
            options.Username ?? string.Empty,
            options.Password ?? string.Empty,
            options.ClientId,
            options.UseTls ? "tls" : "plain");
}
