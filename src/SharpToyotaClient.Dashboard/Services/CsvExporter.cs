using System.Globalization;
using System.Text;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Renders trip lists as CSV for the download button and the JSON API.
/// </summary>
public static class CsvExporter
{
    /// <summary>The header row, kept in sync with <see cref="ToCsv"/>.</summary>
    public const string Header =
        "trip_id,started_utc,ended_utc,distance_km,duration_minutes,avg_speed_kmh,max_speed_kmh," +
        "energy_kwh,kwh_per_100km,start_lat,start_lon,end_lat,end_lon";

    /// <summary>Renders the trips as RFC 4180 CSV (comma separated, quotes when needed).</summary>
    public static string ToCsv(IEnumerable<TripRecord> trips)
    {
        ArgumentNullException.ThrowIfNull(trips);

        var builder = new StringBuilder(Header.Length + 0x100);
        builder.AppendLine(Header);

        foreach (var trip in trips)
        {
            builder
                .Append(Escape(trip.TripId)).Append(',')
                .Append(trip.StartedUtc.ToDb()).Append(',')
                .Append(trip.EndedUtc?.ToDb() ?? string.Empty).Append(',')
                .Append(Format(trip.DistanceKm, "0.##")).Append(',')
                .Append(trip.DurationMinutes.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Format(trip.AvgSpeedKmh, "0.#")).Append(',')
                .Append(Format(trip.MaxSpeedKmh, "0.#")).Append(',')
                .Append(Format(trip.EnergyKwh, "0.##")).Append(',')
                .Append(Format(trip.KwhPer100Km, "0.#")).Append(',')
                .Append(Format(trip.StartLat, "0.######")).Append(',')
                .Append(Format(trip.StartLon, "0.######")).Append(',')
                .Append(Format(trip.EndLat, "0.######")).Append(',')
                .Append(Format(trip.EndLon, "0.######"))
                .AppendLine();
        }

        return builder.ToString();
    }

    private static string Format(double? value, string format) =>
        value is null ? string.Empty : value.Value.ToString(format, CultureInfo.InvariantCulture);

    private static string Escape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
        {
            return string.Concat('"', value.Replace("\"", "\"\"", StringComparison.Ordinal), '"');
        }

        return value;
    }
}
