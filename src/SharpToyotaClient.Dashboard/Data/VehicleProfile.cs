namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Known EV profiles used as defaults when the owner has not configured a value. The dashboard stays
/// model-agnostic; a profile only supplies sane starting points for capacity, reference consumption and
/// the maximum AC/DC power so the first report is useful instead of generic.
/// </summary>
/// <param name="Key">Stable key (also used in docs/tests).</param>
/// <param name="DisplayName">Name shown in the UI.</param>
/// <param name="ModelMatchers">Normalised substrings that identify the model in Toyota's description.</param>
/// <param name="UsableBatteryKwh">Usable (net) battery capacity in kWh.</param>
/// <param name="GrossBatteryKwh">Gross battery capacity in kWh, for reference.</param>
/// <param name="ReferenceKwhPer100Km">Real-world mixed reference consumption in kWh per 100 km.</param>
/// <param name="MaxAcPowerKw">Maximum AC charging power in kW.</param>
/// <param name="MaxDcPowerKw">Maximum DC fast-charging power in kW.</param>
public sealed record VehicleProfile(
    string Key,
    string DisplayName,
    IReadOnlyList<string> ModelMatchers,
    double UsableBatteryKwh,
    double GrossBatteryKwh,
    double ReferenceKwhPer100Km,
    double MaxAcPowerKw,
    double MaxDcPowerKw)
{
    /// <summary>Toyota bZ4X (2022–2024): 71.4 kWh gross, ~64 kWh usable, 11 kW AC, 150 kW DC.</summary>
    public static VehicleProfile Bz4X { get; } = new(
        Key: "bz4x",
        DisplayName: "Toyota bZ4X",
        ModelMatchers: ["bz4x", "dsuv"],
        UsableBatteryKwh: 64.0,
        GrossBatteryKwh: 71.4,
        ReferenceKwhPer100Km: 18.0,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0);

    /// <summary>Profiles the resolver knows about.</summary>
    public static IReadOnlyList<VehicleProfile> Known { get; } = [Bz4X];

    /// <summary>True when Toyota's model description matches this profile.</summary>
    public bool Matches(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return false;
        }

        var normalised = model
            .Trim()
            .ToLowerInvariant()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);

        return ModelMatchers.Any(matcher => normalised.Contains(matcher, StringComparison.Ordinal));
    }

    /// <summary>Returns the profile for a model description, or <see langword="null"/>.</summary>
    public static VehicleProfile? ForModel(string? model) =>
        Known.FirstOrDefault(profile => profile.Matches(model));
}
