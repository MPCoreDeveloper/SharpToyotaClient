namespace SharpToyotaClient.Models;

/// <summary>
/// Optional query options for <see cref="Interfaces.IMyToyotaClient.GetTripsAsync"/>.
/// All members have sensible defaults so the parameter-heavy overload stays out of the way
/// for the common "date range only" case.
/// </summary>
public sealed class TripQueryOptions
{
    /// <summary>
    /// Request the detailed route (polyline) for each trip. Default: <see langword="false"/>.
    /// </summary>
    public bool Route { get; set; }

    /// <summary>
    /// Request an aggregated summary of the trips. Default: <see langword="true"/>.
    /// </summary>
    public bool Summary { get; set; } = true;

    /// <summary>
    /// Maximum number of trips to return. Default: <c>50</c>.
    /// </summary>
    public int Limit { get; set; } = 50;

    /// <summary>
    /// Number of trips to skip, for paging. Default: <c>0</c>.
    /// </summary>
    public int Offset { get; set; }
}