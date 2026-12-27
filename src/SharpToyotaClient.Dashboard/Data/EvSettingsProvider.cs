using System.Globalization;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Resolves the effective EV parameters: runtime overrides saved in <c>app_settings</c> first, then
/// the container/add-on configuration.
/// </summary>
/// <remarks>
/// Keys are stored per vehicle so an account with two EVs can use a different usable capacity for
/// each; the global defaults live under <c>energy.*</c>:
/// <list type="bullet">
/// <item><c>energy.profile.&lt;VIN&gt;</c> — selected profile key (empty = model detection)</item>
/// <item><c>energy.capacity_kwh.&lt;VIN&gt;</c> — usable battery capacity in kWh</item>
/// <item><c>energy.price_per_kwh</c> — electricity price in euro per kWh</item>
/// <item><c>energy.ac_efficiency_pct</c> / <c>energy.dc_efficiency_pct</c> — charging efficiency</item>
/// </list>
/// </remarks>
public sealed class EvSettingsProvider(
    SettingsRepository settings,
    VehicleRepository vehicles,
    IOptions<DashboardOptions> options)
{
    /// <summary>Global electricity price key.</summary>
    public const string PriceKey = "energy.price_per_kwh";

    /// <summary>Global AC charging efficiency key.</summary>
    public const string AcEfficiencyKey = "energy.ac_efficiency_pct";

    /// <summary>Global DC charging efficiency key.</summary>
    public const string DcEfficiencyKey = "energy.dc_efficiency_pct";

    /// <summary>Capacity key used when a vehicle has no specific value.</summary>
    public const string DefaultCapacityKey = "energy.capacity_kwh.default";

    /// <summary>Per-vehicle usable capacity key.</summary>
    public static string CapacityKey(string vin) => $"energy.capacity_kwh.{vin.Trim().ToUpperInvariant()}";

    /// <summary>Per-vehicle selected profile key (empty or unknown falls back to model detection).</summary>
    public static string ProfileKey(string vin) => $"energy.profile.{vin.Trim().ToUpperInvariant()}";

    /// <summary>Returns the effective parameters for a vehicle.</summary>
    public async Task<EvParameters> GetAsync(string? vin, CancellationToken cancellationToken = default)
    {
        var all = await settings.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var vehicle = vin is null
            ? null
            : await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);

        return FromSettings(all, vin, vehicle?.Model, vehicle?.Year);
    }

    /// <summary>Returns the selected or auto-detected profile for a vehicle, or <see langword="null"/>.</summary>
    public async Task<VehicleProfile?> GetProfileAsync(string vin, CancellationToken cancellationToken = default)
    {
        var all = await settings.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
        return ResolveProfile(all, vin, vehicle?.Model, vehicle?.Year);
    }

    /// <summary>Returns the explicitly selected profile key, or <see langword="null"/> when auto-detecting.</summary>
    public async Task<string?> GetSelectedProfileKeyAsync(
        string vin,
        CancellationToken cancellationToken = default)
    {
        var all = await settings.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return all.TryGetValue(ProfileKey(vin), out var key) && VehicleProfile.ForKey(key) is not null
            ? key
            : null;
    }

    /// <summary>Pure resolution used by tests and the async wrapper.</summary>
    public EvParameters FromSettings(
        IReadOnlyDictionary<string, string> values,
        string? vin,
        string? model = null,
        int? year = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var fallback = options.Value;
        var profile = ResolveProfile(values, vin, model, year);

        var capacity = vin is not null && TryGet(values, CapacityKey(vin), out var perVehicle)
            ? perVehicle
            : TryGet(values, DefaultCapacityKey, out var configuredDefault)
                ? configuredDefault
                : profile?.UsableBatteryKwh ?? fallback.DefaultBatteryCapacityKwh;

        var price = TryGet(values, PriceKey, out var configuredPrice)
            ? configuredPrice
            : fallback.ElectricityPricePerKwh;

        var ac = TryGet(values, AcEfficiencyKey, out var configuredAc)
            ? configuredAc
            : fallback.AcEfficiencyPercent;

        var dc = TryGet(values, DcEfficiencyKey, out var configuredDc)
            ? configuredDc
            : fallback.DcEfficiencyPercent;

        return new EvParameters(
            capacity,
            price,
            ac,
            dc,
            ReferenceKwhPer100Km: profile?.ReferenceKwhPer100Km,
            ProfileName: profile?.DisplayName,
            MaxAcPowerKw: profile?.MaxAcPowerKw,
            MaxDcPowerKw: profile?.MaxDcPowerKw,
            GrossBatteryKwh: profile?.GrossBatteryKwh,
            AcPhases: profile?.AcPhases).Sanitised();
    }

    /// <summary>Stores the defaults and any per-vehicle capacities (zero or negative clears one).</summary>
    public Task SaveAsync(
        EvParameters defaults,
        IReadOnlyDictionary<string, double> perVehicleCapacity,
        CancellationToken cancellationToken = default) =>
        SaveAsync(defaults, perVehicleCapacity, perVehicleProfile: null, cancellationToken: cancellationToken);

    /// <summary>
    /// Stores the defaults, per-vehicle capacities (zero clears) and selected profile keys
    /// (<see langword="null"/>/empty clears, which restores automatic model detection).
    /// </summary>
    public async Task SaveAsync(
        EvParameters defaults,
        IReadOnlyDictionary<string, double> perVehicleCapacity,
        IReadOnlyDictionary<string, string?>? perVehicleProfile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(perVehicleCapacity);

        var sanitised = defaults.Sanitised();
        await settings.SetAsync(PriceKey, Db(sanitised.PricePerKwh), cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(AcEfficiencyKey, Db(sanitised.AcEfficiencyPercent), cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(DcEfficiencyKey, Db(sanitised.DcEfficiencyPercent), cancellationToken).ConfigureAwait(false);

        foreach (var (vin, capacity) in perVehicleCapacity)
        {
            var key = CapacityKey(vin);
            if (capacity > 0)
            {
                await settings.SetAsync(key, Db(Math.Clamp(capacity, 5, 250)), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await settings.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
            }
        }

        if (perVehicleProfile is not null)
        {
            foreach (var (vin, profileKey) in perVehicleProfile)
            {
                var key = ProfileKey(vin);
                if (VehicleProfile.ForKey(profileKey) is { } profile)
                {
                    await settings.SetAsync(key, profile.Key, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await settings.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>An explicitly selected profile wins; otherwise the model description decides.</summary>
    private static VehicleProfile? ResolveProfile(
        IReadOnlyDictionary<string, string> values,
        string? vin,
        string? model,
        int? year)
    {
        if (vin is not null &&
            values.TryGetValue(ProfileKey(vin), out var selectedKey) &&
            VehicleProfile.ForKey(selectedKey) is { } selected)
        {
            return selected;
        }

        return VehicleProfile.ForModel(model, year);
    }

    private static bool TryGet(IReadOnlyDictionary<string, string> values, string key, out double parsed)
    {
        parsed = 0;
        return values.TryGetValue(key, out var text) &&
               double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
               parsed > 0;
    }

    private static string Db(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
