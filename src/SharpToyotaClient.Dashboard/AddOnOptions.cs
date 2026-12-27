using System.Globalization;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard;

/// <summary>
/// Reads the Home Assistant add-on options file (<c>/data/options.json</c>) so the same image works
/// natively as an add-on without s6-overlay or bashio.
/// </summary>
/// <remarks>
/// Precedence: environment variables win over add-on options, and add-on options win over
/// <c>appsettings.json</c>. When the file is absent every value is <see langword="null"/> and the
/// container behaves exactly like a plain Docker deployment.
/// </remarks>
public sealed record AddOnOptions(
    string? ToyotaUsername = null,
    string? ToyotaPassword = null,
    string? DatabasePassword = null,
    string? DashboardPassword = null,
    bool? EnableRemoteCommands = null,
    int? SyncIntervalMinutes = null,
    int? TripLookbackDays = null,
    int? SnapshotRetentionDays = null,
    int? ServiceIntervalKm = null,
    double? BatteryCapacityKwh = null,
    double? ElectricityPricePerKwh = null,
    double? AcEfficiencyPercent = null,
    double? DcEfficiencyPercent = null,
    int? EnergyLookbackDays = null,
    string? WeatherProvider = null,
    double? WeatherLatitude = null,
    double? WeatherLongitude = null,
    int? WeatherCacheMinutes = null,
    string? MqttHost = null,
    int? MqttPort = null,
    string? MqttUsername = null,
    string? MqttPassword = null,
    string? MqttDiscoveryPrefix = null)
{
    /// <summary>The add-on options file location used by Home Assistant.</summary>
    public const string DefaultPath = "/data/options.json";

    /// <summary>An instance with every value unset.</summary>
    public static AddOnOptions Empty { get; } = new();

    /// <summary>Loads the options file; returns <see cref="Empty"/> when it cannot be read.</summary>
    public static AddOnOptions Load(string path = DefaultPath)
    {
        try
        {
            if (!File.Exists(path))
            {
                return Empty;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;

            return new AddOnOptions(
                ToyotaUsername: ReadString(root, "toyota_username"),
                ToyotaPassword: ReadString(root, "toyota_password"),
                DatabasePassword: ReadString(root, "database_password"),
                DashboardPassword: ReadString(root, "dashboard_password"),
                EnableRemoteCommands: ReadBool(root, "enable_remote_commands"),
                SyncIntervalMinutes: ReadInt(root, "sync_interval_minutes"),
                TripLookbackDays: ReadInt(root, "trip_lookback_days"),
                SnapshotRetentionDays: ReadInt(root, "snapshot_retention_days"),
                ServiceIntervalKm: ReadInt(root, "service_interval_km"),
                BatteryCapacityKwh: ReadDouble(root, "ev_battery_capacity_kwh"),
                ElectricityPricePerKwh: ReadDouble(root, "electricity_price_per_kwh"),
                AcEfficiencyPercent: ReadDouble(root, "ev_ac_efficiency"),
                DcEfficiencyPercent: ReadDouble(root, "ev_dc_efficiency"),
                EnergyLookbackDays: ReadInt(root, "energy_lookback_days"),
                WeatherProvider: ReadString(root, "weather_provider"),
                WeatherLatitude: ReadDouble(root, "weather_latitude"),
                WeatherLongitude: ReadDouble(root, "weather_longitude"),
                WeatherCacheMinutes: ReadInt(root, "weather_cache_minutes"),
                MqttHost: ReadString(root, "mqtt_host"),
                MqttPort: ReadInt(root, "mqtt_port"),
                MqttUsername: ReadString(root, "mqtt_username"),
                MqttPassword: ReadString(root, "mqtt_password"),
                MqttDiscoveryPrefix: ReadString(root, "mqtt_discovery_prefix"));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Empty;
        }
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    private static double? ReadDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var number) => number,
            JsonValueKind.String when double.TryParse(
                value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
    }

    private static bool? ReadBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }
}
