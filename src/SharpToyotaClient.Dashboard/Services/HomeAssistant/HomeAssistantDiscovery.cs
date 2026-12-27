using System.Text.Json;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.HomeAssistant;

/// <summary>One discovered Home Assistant entity: the config topic plus its JSON payload.</summary>
/// <param name="Component">sensor, binary_sensor, device_tracker, lock, switch or button.</param>
/// <param name="ObjectId">Stable entity identifier (e.g. <c>battery_level</c>).</param>
/// <param name="Topic">Retained discovery topic.</param>
/// <param name="Payload">Discovery payload.</param>
public sealed record DiscoveredEntity(string Component, string ObjectId, string Topic, string Payload);

/// <summary>
/// Builds Home Assistant MQTT discovery payloads and state payloads.
/// </summary>
/// <remarks>
/// Pure functions only: no MQTT types leak into this class, so the payloads can be asserted in unit
/// tests. Topic layout and entity ids are documented in
/// <c>specs/001-toyota-dashboard/contracts/mqtt-home-assistant.md</c>.
/// </remarks>
public static partial class HomeAssistantDiscovery
{
    /// <summary>Name reported in the <c>origin</c> block of every discovery payload.</summary>
    public const string OriginName = "SharpToyotaClient.Dashboard";

    /// <summary>Node id used in discovery topics for a VIN.</summary>
    public static string NodeId(string vin) => $"toyota_{vin.ToLowerInvariant()}";

    /// <summary>
    /// Availability topic shared by every entity and by the broker Last-Will, so an unclean stop
    /// marks all entities unavailable at once.
    /// </summary>
    public static string AvailabilityTopic(MqttOptions options) =>
        $"{options.BaseTopic}/bridge/availability";

    /// <summary>State topic for a component/object pair.</summary>
    public static string StateTopic(MqttOptions options, string vin, string component, string objectId) =>
        $"{options.BaseTopic}/{vin}/{component}/{objectId}";

    /// <summary>State topic for a nested component/sub/object triple (e.g. switch/climate/state).</summary>
    public static string StateTopic(MqttOptions options, string vin, string component, string sub, string objectId) =>
        $"{options.BaseTopic}/{vin}/{component}/{sub}/{objectId}";

    /// <summary>Discovery topic for a component/object pair.</summary>
    public static string DiscoveryTopic(MqttOptions options, string vin, string component, string objectId) =>
        $"{options.DiscoveryPrefix}/{component}/{NodeId(vin)}/{objectId}/config";

    // MORE
}
