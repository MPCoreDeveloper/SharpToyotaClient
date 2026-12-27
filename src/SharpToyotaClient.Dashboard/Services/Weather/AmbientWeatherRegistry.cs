using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Resolves the configured provider key to the client that can serve it.
/// </summary>
/// <param name="clients">Every registered provider client.</param>
public sealed class AmbientWeatherRegistry(IEnumerable<IAmbientWeatherClient> clients)
{
    private readonly Dictionary<string, IAmbientWeatherClient> _byName =
        clients.ToDictionary(client => client.Name, StringComparer.Ordinal);

    /// <summary>Provider keys this build can actually serve.</summary>
    public IReadOnlyCollection<string> Available => _byName.Keys;

    /// <summary>Returns the client for a configured value, or <see langword="null"/> when it is off.</summary>
    /// <param name="provider">Value from settings, an environment variable or an add-on option.</param>
    public IAmbientWeatherClient? Resolve(string? provider) =>
        WeatherProviders.Normalize(provider) is { } key && _byName.TryGetValue(key, out var client)
            ? client
            : null;
}
