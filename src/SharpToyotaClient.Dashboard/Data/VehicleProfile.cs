namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Known EV profiles used as defaults when the owner has not configured a value. The dashboard stays
/// model-agnostic; a profile only supplies sane starting points for capacity, reference consumption and
/// the maximum AC/DC power so the first report is useful instead of generic.
/// </summary>
/// <remarks>
/// Toyota does not expose the trim, wheels or on-board charger through the API, so only the base model
/// and year are detected automatically. Profiles with an empty <see cref="ModelMatchers"/> list are selectable in
/// Settings but never auto-detected: the owner knows whether the car has a 1-phase 6.6 kW or a 3-phase
/// 11/22 kW charger. Capacity, gross capacity, consumption and charging power come from Toyota press
/// material and EV Database specifications for the European market.
/// </remarks>
/// <param name="Key">Stable key (also used in docs/tests).</param>
/// <param name="DisplayName">Name shown in the UI.</param>
/// <param name="ModelMatchers">Normalised substrings that identify the model in Toyota's description.</param>
/// <param name="UsableBatteryKwh">Usable (net) battery capacity in kWh.</param>
/// <param name="GrossBatteryKwh">Gross battery capacity in kWh, for reference.</param>
/// <param name="ReferenceKwhPer100Km">Real-world mixed reference consumption in kWh per 100 km.</param>
/// <param name="MaxAcPowerKw">Maximum AC charging power in kW.</param>
/// <param name="MaxDcPowerKw">Maximum DC fast-charging power in kW.</param>
/// <param name="AcPhases">Number of AC phases (1 or 3), when known.</param>
/// <param name="Notes">Short explanation shown under the profile picker.</param>
public sealed record VehicleProfile(
    string Key,
    string DisplayName,
    IReadOnlyList<string> ModelMatchers,
    double UsableBatteryKwh,
    double GrossBatteryKwh,
    double ReferenceKwhPer100Km,
    double MaxAcPowerKw,
    double MaxDcPowerKw,
    int? AcPhases = null,
    string? Notes = null)
{
    /// <summary>
    /// Toyota bZ4X (2022–2024): 71.4 kWh gross, 64 kWh usable, 11 kW three-phase AC (6.6 kW
    /// single-phase on launch cars), 150 kW DC. This is the auto-detected base profile.
    /// </summary>
    public static VehicleProfile Bz4X { get; } = new(
        Key: "bz4x",
        DisplayName: "Toyota bZ4X",
        ModelMatchers: ["bz4x", "dsuv"],
        UsableBatteryKwh: 64.0,
        GrossBatteryKwh: 71.4,
        ReferenceKwhPer100Km: 18.3,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "2022–2024, 71.4 kWh gross. 11 kW three-phase from late 2022; launch cars had 6.6 kW single-phase.");

    /// <summary>Toyota bZ4X Touring (2026): 74.7 kWh gross, 71 kWh usable, 11 kW AC, 150 kW DC.</summary>
    public static VehicleProfile Bz4XTouring { get; } = new(
        Key: "bz4x-touring",
        DisplayName: "Toyota bZ4X Touring (2026)",
        ModelMatchers: ["bz4xtouring", "bztouring"],
        UsableBatteryKwh: 71.0,
        GrossBatteryKwh: 74.7,
        ReferenceKwhPer100Km: 17.8,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "74.7 kWh gross. 11 kW three-phase AC; 150 kW DC. Select the AWD or 22 kW preset when applicable.");

    /// <summary>Toyota C-HR+ (2026): 57.7 kWh gross, 54 kWh usable, 11 kW AC, 150 kW DC.</summary>
    public static VehicleProfile CHrPlus { get; } = new(
        Key: "chrplus",
        DisplayName: "Toyota C-HR+",
        ModelMatchers: ["chr+", "chrplus"],
        UsableBatteryKwh: 54.0,
        GrossBatteryKwh: 57.7,
        ReferenceKwhPer100Km: 16.6,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "57.7 kWh gross base version. 11 kW three-phase AC; 22 kW is available on higher grades.");

    /// <summary>Early bZ4X with the 6.6 kW single-phase on-board charger.</summary>
    public static VehicleProfile Bz4X2022SinglePhase { get; } = new(
        Key: "bz4x-2022-1phase",
        DisplayName: "Toyota bZ4X 2022–2024 · 1-phase 6.6 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 64.0,
        GrossBatteryKwh: 71.4,
        ReferenceKwhPer100Km: 18.3,
        MaxAcPowerKw: 6.6,
        MaxDcPowerKw: 150.0,
        AcPhases: 1,
        Notes: "Launch models with the 6.6 kW single-phase on-board charger. 71.4 kWh gross / 64 kWh usable.");

    /// <summary>
    /// The owner's 2022 bZ4X Premium Launch Edition: 20-inch wheels, glass roof, 1-phase charger and an
    /// Enode-calibrated annual average of 19.4 kWh/100 km.
    /// </summary>
    public static VehicleProfile Bz4X2022LaunchEdition { get; } = new(
        Key: "bz4x-2022-launch-edition",
        DisplayName: "Toyota bZ4X 2022 Launch Edition · 20\" · glass roof",
        ModelMatchers: [],
        UsableBatteryKwh: 64.0,
        GrossBatteryKwh: 71.4,
        ReferenceKwhPer100Km: 19.4,
        MaxAcPowerKw: 6.6,
        MaxDcPowerKw: 150.0,
        AcPhases: 1,
        Notes: "Premium Launch Edition with 20-inch wheels, glass roof and 1-phase 6.6 kW charger. Reference 19.4 kWh/100 km (Enode annual average).");

    /// <summary>The same Launch Edition trim with the optional three-phase 11 kW charger.</summary>
    public static VehicleProfile Bz4X2022LaunchEdition3Phase { get; } = new(
        Key: "bz4x-2022-launch-edition-3phase",
        DisplayName: "Toyota bZ4X 2022 Launch Edition · 20\" · glass roof · 3-phase",
        ModelMatchers: [],
        UsableBatteryKwh: 64.0,
        GrossBatteryKwh: 71.4,
        ReferenceKwhPer100Km: 19.4,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "Launch Edition trim with 20-inch wheels, glass roof and the 11 kW three-phase charger. Reference 19.4 kWh/100 km (Enode annual average).");

    /// <summary>bZ4X 2022–2024 AWD with the three-phase 11 kW charger.</summary>
    public static VehicleProfile Bz4X2022Awd { get; } = new(
        Key: "bz4x-2022-awd",
        DisplayName: "Toyota bZ4X 2022–2024 AWD · 3-phase 11 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 64.0,
        GrossBatteryKwh: 71.4,
        ReferenceKwhPer100Km: 18.6,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "AWD with the 11 kW three-phase charger. 71.4 kWh gross / 64 kWh usable.");

    /// <summary>bZ4X 2025+ with the new 57.7 kWh gross battery (Icon FWD).</summary>
    public static VehicleProfile Bz4X2025Small { get; } = new(
        Key: "bz4x-2025-577",
        DisplayName: "Toyota bZ4X 2025+ · 57.7 kWh · 11 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 54.0,
        GrossBatteryKwh: 57.7,
        ReferenceKwhPer100Km: 17.7,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "Icon FWD with the 57.7 kWh gross battery (54 kWh usable). 11 kW three-phase AC; 150 kW DC.");

    /// <summary>bZ4X 2025+ with the 73.1 kWh gross battery and 11 kW charger.</summary>
    public static VehicleProfile Bz4X2025Large11 { get; } = new(
        Key: "bz4x-2025-731-11",
        DisplayName: "Toyota bZ4X 2025+ · 73.1 kWh · 11 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 69.0,
        GrossBatteryKwh: 73.1,
        ReferenceKwhPer100Km: 17.9,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "73.1 kWh gross / 69 kWh usable. 11 kW three-phase AC; 150 kW DC; 28 min 10–80%.");

    /// <summary>bZ4X 2025+ with the 73.1 kWh gross battery and 22 kW charger.</summary>
    public static VehicleProfile Bz4X2025Large22 { get; } = new(
        Key: "bz4x-2025-731-22",
        DisplayName: "Toyota bZ4X 2025+ · 73.1 kWh · 22 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 69.0,
        GrossBatteryKwh: 73.1,
        ReferenceKwhPer100Km: 17.9,
        MaxAcPowerKw: 22.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "73.1 kWh gross / 69 kWh usable. 22 kW three-phase AC (high grade); 150 kW DC.");

    /// <summary>bZ4X 2025+ AWD with the 73.1 kWh gross battery and 22 kW charger.</summary>
    public static VehicleProfile Bz4X2025Awd22 { get; } = new(
        Key: "bz4x-2025-awd-22",
        DisplayName: "Toyota bZ4X 2025+ AWD · 73.1 kWh · 22 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 69.0,
        GrossBatteryKwh: 73.1,
        ReferenceKwhPer100Km: 18.4,
        MaxAcPowerKw: 22.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "AWD, 73.1 kWh gross / 69 kWh usable. 22 kW three-phase AC; 150 kW DC.");

    /// <summary>bZ4X Touring 2026 AWD with the 74.7 kWh gross battery and 22 kW charger.</summary>
    public static VehicleProfile Bz4XTouringAwd22 { get; } = new(
        Key: "bz4x-touring-awd-22",
        DisplayName: "Toyota bZ4X Touring 2026 AWD · 22 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 71.0,
        GrossBatteryKwh: 74.7,
        ReferenceKwhPer100Km: 18.4,
        MaxAcPowerKw: 22.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "Touring AWD, 74.7 kWh gross / 71 kWh usable. 22 kW three-phase AC; 150 kW DC.");

    /// <summary>C-HR+ with the 57.7 kWh gross battery (54 kWh usable) and 11 kW charger.</summary>
    public static VehicleProfile CHrPlusSmall { get; } = new(
        Key: "chrplus-577",
        DisplayName: "Toyota C-HR+ · 57.7 kWh · 11 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 54.0,
        GrossBatteryKwh: 57.7,
        ReferenceKwhPer100Km: 16.6,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "57.7 kWh gross / 54 kWh usable. 11 kW three-phase AC; 150 kW DC.");

    /// <summary>C-HR+ with the 77 kWh gross battery (72 kWh usable) and 11 kW charger.</summary>
    public static VehicleProfile CHrPlusLarge11 { get; } = new(
        Key: "chrplus-77-11",
        DisplayName: "Toyota C-HR+ · 77 kWh · 11 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 72.0,
        GrossBatteryKwh: 77.0,
        ReferenceKwhPer100Km: 16.7,
        MaxAcPowerKw: 11.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "77 kWh gross / 72 kWh usable. 11 kW three-phase AC; 150 kW DC.");

    /// <summary>C-HR+ with the 77 kWh gross battery (72 kWh usable) and 22 kW charger.</summary>
    public static VehicleProfile CHrPlusLarge22 { get; } = new(
        Key: "chrplus-77-22",
        DisplayName: "Toyota C-HR+ · 77 kWh · 22 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 72.0,
        GrossBatteryKwh: 77.0,
        ReferenceKwhPer100Km: 16.7,
        MaxAcPowerKw: 22.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "77 kWh gross / 72 kWh usable. 22 kW three-phase AC (high grade); 150 kW DC.");

    /// <summary>C-HR+ AWD with the 77 kWh gross battery (72 kWh usable) and 22 kW charger.</summary>
    public static VehicleProfile CHrPlusAwd22 { get; } = new(
        Key: "chrplus-77-awd-22",
        DisplayName: "Toyota C-HR+ AWD · 77 kWh · 22 kW",
        ModelMatchers: [],
        UsableBatteryKwh: 72.0,
        GrossBatteryKwh: 77.0,
        ReferenceKwhPer100Km: 18.7,
        MaxAcPowerKw: 22.0,
        MaxDcPowerKw: 150.0,
        AcPhases: 3,
        Notes: "C-HR+ AWD, 77 kWh gross / 72 kWh usable. 22 kW three-phase AC; 150 kW DC.");

    /// <summary>Profiles the resolver and the Settings picker know about.</summary>
    /// <remarks>
    /// Specific auto-detected models come before the generic bZ4X profile so “bZ4X Touring” is not
    /// classified as a plain bZ4X. Profiles with no matchers are picker-only.
    /// </remarks>
    public static IReadOnlyList<VehicleProfile> Known { get; } =
    [
        Bz4XTouring,
        CHrPlus,
        Bz4X,
        Bz4X2022SinglePhase,
        Bz4X2022LaunchEdition,
        Bz4X2022LaunchEdition3Phase,
        Bz4X2022Awd,
        Bz4X2025Small,
        Bz4X2025Large11,
        Bz4X2025Large22,
        Bz4X2025Awd22,
        Bz4XTouringAwd22,
        CHrPlusSmall,
        CHrPlusLarge11,
        CHrPlusLarge22,
        CHrPlusAwd22,
    ];

    /// <summary>True when Toyota's model description matches this profile.</summary>
    public bool Matches(string? model)
    {
        if (string.IsNullOrWhiteSpace(model) || ModelMatchers.Count == 0)
        {
            return false;
        }

        var normalised = Normalise(model);

        return ModelMatchers.Any(matcher => normalised.Contains(matcher, StringComparison.Ordinal));
    }

    /// <summary>
    /// Returns the auto-detected profile for a model description, or <see langword="null"/>. When the
    /// model year is known, a 2025+ bZ4X defaults to the 73.1 kWh/11 kW facelift instead of the 2022–2024
    /// 64 kWh pack; the owner can still pick the 57.7 kWh or 22 kW preset explicitly.
    /// </summary>
    public static VehicleProfile? ForModel(string? model, int? year = null)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        var normalised = Normalise(model);
        if (normalised.Contains("bz4xtouring", StringComparison.Ordinal) ||
            normalised.Contains("bztouring", StringComparison.Ordinal))
        {
            return Bz4XTouring;
        }

        var isBz4X = normalised.Contains("bz4x", StringComparison.Ordinal) ||
                     normalised.Contains("dsuv", StringComparison.Ordinal);
        if (year is >= 2025 && isBz4X)
        {
            return Bz4X2025Large11;
        }

        return Known.FirstOrDefault(profile => profile.Matches(model));
    }

    /// <summary>Returns the profile with a stable key, or <see langword="null"/> for an unknown key.</summary>
    public static VehicleProfile? ForKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var trimmed = key.Trim();
        return Known.FirstOrDefault(profile =>
            string.Equals(profile.Key, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Normalises a model description for matching (lowercase, no spaces or hyphens).</summary>
    public static string Normalise(string model) =>
        model.Trim()
            .ToLowerInvariant()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);
}
