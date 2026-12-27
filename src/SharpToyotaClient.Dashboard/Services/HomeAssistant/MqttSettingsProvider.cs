using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.HomeAssistant;

/// <summary>Broker settings as entered in the dashboard.</summary>
/// <param name="Host">Broker host; empty disables MQTT.</param>
/// <param name="Port">Broker port.</param>
/// <param name="Username">Optional broker user.</param>
/// <param name="Password">New password; <see langword="null"/> keeps the stored one.</param>
/// <param name="DiscoveryPrefix">Home Assistant discovery prefix.</param>
/// <param name="BaseTopic">State topic prefix.</param>
public sealed record MqttSettingsInput(
    string Host,
    int Port,
    string? Username,
    string? Password,
    string DiscoveryPrefix,
    string BaseTopic);

/// <summary>
/// Merges MQTT settings stored in the dashboard over the configuration/environment defaults.
/// </summary>
/// <remarks>
/// Dashboard values win, so an operator can enable or move the broker from the UI without editing
/// compose files. The password lives in <c>app_secrets</c> (AES-GCM protected); host, port, user,
/// discovery prefix and base topic live in <c>app_settings</c>.
/// </remarks>
public sealed class MqttSettingsProvider(
    DashboardDatabase database,
    SettingsRepository settings,
    SecretStore secrets,
    IOptions<MqttOptions> defaults)
{
    /// <summary>Setting keys used for the non-secret MQTT values.</summary>
    public const string HostKey = "mqtt.host";
    /// <summary>Broker port key.</summary>
    public const string PortKey = "mqtt.port";
    /// <summary>Broker username key.</summary>
    public const string UsernameKey = "mqtt.username";
    /// <summary>Discovery prefix key.</summary>
    public const string DiscoveryPrefixKey = "mqtt.discovery_prefix";
    /// <summary>State topic prefix key.</summary>
    public const string BaseTopicKey = "mqtt.base_topic";
    /// <summary>Secret key for the broker password.</summary>
    public const string PasswordSecretKey = "mqtt.password";

    /// <summary>Builds the effective options (dashboard over configuration).</summary>
    public async Task<MqttOptions> GetAsync(CancellationToken cancellationToken = default)
    {
        var fallback = defaults.Value;
        var effective = new MqttOptions
        {
            Host = fallback.Host,
            Port = fallback.Port,
            Username = fallback.Username,
            Password = fallback.Password,
            DiscoveryPrefix = fallback.DiscoveryPrefix,
            BaseTopic = fallback.BaseTopic,
            ClientId = fallback.ClientId,
            UseTls = fallback.UseTls,
        };

        if (database.IsLocked)
        {
            return effective;
        }

        effective.Host = await settings.GetAsync(HostKey, cancellationToken).ConfigureAwait(false) ?? effective.Host;

        var portText = await settings.GetAsync(PortKey, cancellationToken).ConfigureAwait(false);
        if (int.TryParse(portText, out var port) && port is > 0 and <= 65535)
        {
            effective.Port = port;
        }

        var username = await settings.GetAsync(UsernameKey, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(username))
        {
            effective.Username = username;
        }

        var discoveryPrefix = await settings.GetAsync(DiscoveryPrefixKey, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(discoveryPrefix))
        {
            effective.DiscoveryPrefix = discoveryPrefix;
        }

        var baseTopic = await settings.GetAsync(BaseTopicKey, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(baseTopic))
        {
            effective.BaseTopic = baseTopic;
        }

        var password = await secrets.GetAsync(PasswordSecretKey, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(password))
        {
            effective.Password = password;
        }

        return effective;
    }

    /// <summary>Stores the settings entered in the dashboard.</summary>
    public async Task SaveAsync(MqttSettingsInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (database.IsLocked)
        {
            throw new DatabaseLockedException();
        }

        await settings.SetAsync(HostKey, input.Host.Trim(), cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(PortKey, Math.Clamp(input.Port, 1, 65535).ToString(), cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(UsernameKey, input.Username?.Trim() ?? string.Empty, cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(DiscoveryPrefixKey, input.DiscoveryPrefix.Trim(), cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(BaseTopicKey, input.BaseTopic.Trim(), cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(input.Password))
        {
            await secrets.SetAsync(PasswordSecretKey, input.Password, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Removes the dashboard-stored MQTT settings (configuration defaults apply again).</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        if (database.IsLocked)
        {
            throw new DatabaseLockedException();
        }

        foreach (var key in new[] { HostKey, PortKey, UsernameKey, DiscoveryPrefixKey, BaseTopicKey })
        {
            await settings.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
        }

        await secrets.RemoveAsync(PasswordSecretKey, cancellationToken).ConfigureAwait(false);
    }
}
