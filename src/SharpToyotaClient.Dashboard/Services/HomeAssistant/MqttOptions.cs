using System.ComponentModel.DataAnnotations;

namespace SharpToyotaClient.Dashboard.Services.HomeAssistant;

/// <summary>Broker connection settings, bound from <c>HomeAssistant:Mqtt</c>.</summary>
public sealed class MqttOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "HomeAssistant:Mqtt";

    /// <summary>Broker host name; empty disables MQTT publishing entirely.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Broker port (1883 plain, 8883 TLS).</summary>
    public int Port { get; set; } = 1883;

    /// <summary>Optional broker username.</summary>
    public string? Username { get; set; }

    /// <summary>Optional broker password.</summary>
    public string? Password { get; set; }

    /// <summary>Home Assistant discovery prefix.</summary>
    [Required]
    public string DiscoveryPrefix { get; set; } = "homeassistant";

    /// <summary>Prefix for the state topics owned by this dashboard.</summary>
    [Required]
    public string BaseTopic { get; set; } = "toyota";

    /// <summary>MQTT client identifier; must be stable for a persistent session.</summary>
    public string ClientId { get; set; } = $"toyota-dashboard-{Environment.MachineName.ToLowerInvariant()}";

    /// <summary>Use TLS (port 8883 by convention).</summary>
    public bool UseTls { get; set; }

    /// <summary>True when a broker is configured.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host);
}
