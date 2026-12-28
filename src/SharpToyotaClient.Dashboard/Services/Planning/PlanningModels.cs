using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>A WGS84 position used by the planner, optionally with the terrain elevation.</summary>
/// <param name="Latitude">Latitude in degrees.</param>
/// <param name="Longitude">Longitude in degrees.</param>
/// <param name="ElevationM">Terrain elevation in metres when the router reported one.</param>
public sealed record GeoPoint(double Latitude, double Longitude, double? ElevationM = null)
{
    /// <summary>True when the coordinates are inside the valid WGS84 ranges.</summary>
    public bool IsValid => Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;
}

/// <summary>One stretch of the route between two consecutive way points of the routing engine.</summary>
/// <param name="DistanceKm">Length of the stretch.</param>
/// <param name="DurationMinutes">Time the router expects for it.</param>
/// <param name="SpeedLimitKmh">Posted limit when the provider reports it.</param>
/// <param name="RoadClass">OpenStreetMap <c>highway</c> value when the provider reports it.</param>
/// <param name="ClimbM">Metres climbed in this stretch.</param>
/// <param name="DescentM">Metres descended in this stretch.</param>
/// <param name="BearingDeg">Initial bearing, 0 = north, clockwise.</param>
/// <param name="Start">Position where the stretch begins.</param>
public sealed record RouteSegment(
    double DistanceKm,
    double DurationMinutes,
    double? SpeedLimitKmh,
    string? RoadClass,
    double ClimbM,
    double DescentM,
    double BearingDeg,
    GeoPoint Start)
{
    /// <summary>Average speed of the stretch in km/h, clamped to a plausible range.</summary>
    public double SpeedKmh => DurationMinutes > 0
        ? Math.Clamp(DistanceKm / (DurationMinutes / 60d), 5, 160)
        : 0;
}

/// <summary>Provider-neutral route: the geometry for a map, the segments for the simulation.</summary>
/// <param name="Provider">Provider key, e.g. <c>brouter</c>.</param>
/// <param name="Profile">Profile the provider actually used.</param>
/// <param name="DistanceKm">Total distance.</param>
/// <param name="DurationMinutes">Total duration reported by the provider.</param>
/// <param name="Geometry">Points along the route, downsampled for the response.</param>
/// <param name="Segments">Stretches the energy model walks through.</param>
public sealed record RoutePath(
    string Provider,
    string Profile,
    double DistanceKm,
    double DurationMinutes,
    IReadOnlyList<GeoPoint> Geometry,
    IReadOnlyList<RouteSegment> Segments)
{
    /// <summary>True when at least one point carries an elevation.</summary>
    public bool HasElevation => Geometry.Any(point => point.ElevationM is not null);
}

/// <summary>The forecast at one point of the route, for the moment the car is expected there.</summary>
/// <param name="Point">Position (rounded before it left the process).</param>
/// <param name="ByDistanceKm">Offset from the start.</param>
/// <param name="EtaUtc">Expected passing time.</param>
/// <param name="TemperatureC">Forecast air temperature.</param>
/// <param name="WindSpeedKmh">Forecast wind speed at 10 m.</param>
/// <param name="WindFromDeg">Direction the wind comes from, 0 = north.</param>
public sealed record RouteWeatherSample(
    GeoPoint Point,
    double ByDistanceKm,
    DateTimeOffset EtaUtc,
    double? TemperatureC,
    double? WindSpeedKmh,
    double? WindFromDeg);

/// <summary>Body of <c>POST /api/vehicles/{vin}/plan</c>; every field except the two coordinates is optional.</summary>
/// <param name="Origin">Start of the trip.</param>
/// <param name="Destination">End of the trip.</param>
/// <param name="Waypoints">Optional via points (at most 5).</param>
/// <param name="DepartureUtc">Planned departure; defaults to now.</param>
/// <param name="StartSocPercent">State of charge at departure; defaults to the last snapshot.</param>
/// <param name="ReserveSocPercent">Required state of charge on arrival.</param>
/// <param name="ClimateOn">Whether climate control runs for the whole trip.</param>
/// <param name="StyleFactor">Multiplier on the predicted consumption (0.8 - 1.3).</param>
/// <param name="MassKg">Vehicle mass used for the climb term.</param>
/// <param name="Provider">Routing provider override.</param>
public sealed record RoutePlanRequest(
    GeoPoint? Origin = null,
    GeoPoint? Destination = null,
    IReadOnlyList<GeoPoint>? Waypoints = null,
    DateTimeOffset? DepartureUtc = null,
    double? StartSocPercent = null,
    double? ReserveSocPercent = null,
    bool? ClimateOn = null,
    double? StyleFactor = null,
    double? MassKg = null,
    string? Provider = null)
{
    /// <summary>Every position the router must visit, in order.</summary>
    public IReadOnlyList<GeoPoint> AllPoints()
    {
        var points = new List<GeoPoint>(7);
        if (Origin is not null)
        {
            points.Add(Origin);
        }

        if (Waypoints is not null)
        {
            points.AddRange(Waypoints);
        }

        if (Destination is not null)
        {
            points.Add(Destination);
        }

        return points;
    }
}

/// <summary>One reporting bucket of a plan (~10 km), with the conditions the model used.</summary>
/// <param name="FromKm">Offset where the leg starts.</param>
/// <param name="ToKm">Offset where the leg ends.</param>
/// <param name="DistanceKm">Length of the leg.</param>
/// <param name="EnergyKwh">Energy predicted for the leg.</param>
/// <param name="SocStart">State of charge at the start of the leg.</param>
/// <param name="SocEnd">State of charge at the end of the leg.</param>
/// <param name="AvgSpeedKmh">Distance-weighted average speed.</param>
/// <param name="SpeedLimitKmh">Highest posted limit inside the leg.</param>
/// <param name="RoadClass">Most common road class inside the leg.</param>
/// <param name="ElevationGainM">Metres climbed.</param>
/// <param name="ElevationLossM">Metres descended.</param>
/// <param name="TemperatureC">Forecast temperature used.</param>
/// <param name="WindSpeedKmh">Forecast wind speed used.</param>
/// <param name="HeadwindKmh">Component along the driving direction; negative is a tailwind.</param>
public sealed record RoutePlanLeg(
    double FromKm,
    double ToKm,
    double DistanceKm,
    double EnergyKwh,
    double SocStart,
    double SocEnd,
    double AvgSpeedKmh,
    double? SpeedLimitKmh,
    string? RoadClass,
    double ElevationGainM,
    double ElevationLossM,
    double? TemperatureC,
    double? WindSpeedKmh,
    double? HeadwindKmh);

/// <summary>A machine-readable remark about a plan.</summary>
/// <param name="Code">Stable code, e.g. <c>reserve_breached</c>.</param>
/// <param name="Message">Human readable explanation.</param>
public sealed record PlanWarning(string Code, string Message);

/// <summary>Energy and time of one simulation step, used by the charging planner.</summary>
/// <param name="FromKm">Offset where the step starts.</param>
/// <param name="ToKm">Offset where the step ends.</param>
/// <param name="EnergyKwh">Energy predicted for the step.</param>
/// <param name="Minutes">Driving time of the step.</param>
public sealed record RouteEnergySegment(double FromKm, double ToKm, double EnergyKwh, double Minutes);

/// <summary>One charging stop in a plan.</summary>
/// <param name="Index">1-based order along the route.</param>
/// <param name="Name">Station name.</param>
/// <param name="Km">Offset along the route.</param>
/// <param name="Latitude">Latitude of the station.</param>
/// <param name="Longitude">Longitude of the station.</param>
/// <param name="PowerKw">Power used for the estimate (station capped by the car).</param>
/// <param name="IsDc">True for a DC fast charger.</param>
/// <param name="ArrivalSocPercent">State of charge when arriving.</param>
/// <param name="DepartureSocPercent">State of charge when leaving.</param>
/// <param name="Minutes">Charging time.</param>
/// <param name="Source">Data source of the station.</param>
public sealed record RouteChargeStop(
    int Index,
    string Name,
    double Km,
    double Latitude,
    double Longitude,
    double PowerKw,
    bool IsDc,
    double ArrivalSocPercent,
    double DepartureSocPercent,
    double Minutes,
    string Source);

/// <summary>The answer of <c>POST /api/vehicles/{vin}/plan</c>.</summary>
/// <param name="Vin">Vehicle the plan belongs to.</param>
/// <param name="Profile">EV profile used, when one is configured.</param>
/// <param name="Provider">Routing provider.</param>
/// <param name="PathProfile">Profile the routing provider used.</param>
/// <param name="DistanceKm">Route distance.</param>
/// <param name="DurationMinutes">Route duration.</param>
/// <param name="EnergyKwh">Predicted energy for the whole route.</param>
/// <param name="ConsumptionKwhPer100Km">Predicted average consumption.</param>
/// <param name="StartSocPercent">State of charge at departure.</param>
/// <param name="ArrivalSocPercent">Predicted state of charge on arrival.</param>
/// <param name="ReserveSocPercent">Reserve the plan was tested against.</param>
/// <param name="Feasible">True when the arrival SOC is at or above the reserve.</param>
/// <param name="Quality"><c>measured</c>, <c>mixed</c> or <c>estimated_from_reference</c>.</param>
/// <param name="Weather"><c>forecast</c>, <c>unavailable</c> or <c>beyond_horizon</c>.</param>
/// <param name="Elevation"><c>provider</c> or <c>unavailable</c>.</param>
/// <param name="Legs">Per-bucket breakdown for a chart or table.</param>
/// <param name="Geometry">Downsampled route geometry for a map (no more than ~200 points).</param>
/// <param name="Stops">Charging stops that make the trip feasible; empty when none are needed.</param>
/// <param name="ChargingMinutes">Total charging time of the plan.</param>
/// <param name="TotalMinutes">Driving time plus charging time.</param>
/// <param name="Warnings">Everything the driver should know before leaving.</param>
/// <param name="AsOfUtc">When the plan was calculated.</param>
public sealed record RoutePlan(
    string Vin,
    string? Profile,
    string Provider,
    string PathProfile,
    double DistanceKm,
    double DurationMinutes,
    double EnergyKwh,
    double ConsumptionKwhPer100Km,
    double StartSocPercent,
    double ArrivalSocPercent,
    double ReserveSocPercent,
    bool Feasible,
    string Quality,
    string Weather,
    string Elevation,
    IReadOnlyList<RoutePlanLeg> Legs,
    IReadOnlyList<GeoPoint> Geometry,
    IReadOnlyList<RouteChargeStop> Stops,
    double ChargingMinutes,
    double TotalMinutes,
    IReadOnlyList<PlanWarning> Warnings,
    DateTimeOffset AsOfUtc);

/// <summary>Result of the pure energy calculation, before the service adds provenance.</summary>
/// <param name="EnergyKwh">Total predicted energy.</param>
/// <param name="ArrivalSocPercent">State of charge on arrival (may be clamped at zero).</param>
/// <param name="Legs">Per-bucket breakdown.</param>
/// <param name="Segments">Per-step energy and time, input for the charging planner.</param>
/// <param name="Warnings">Model-level remarks.</param>
/// <param name="Quality"><c>measured</c>, <c>mixed</c> or <c>estimated_from_reference</c>.</param>
public sealed record RouteEnergyOutcome(
    double EnergyKwh,
    double ArrivalSocPercent,
    IReadOnlyList<RoutePlanLeg> Legs,
    IReadOnlyList<RouteEnergySegment> Segments,
    IReadOnlyList<PlanWarning> Warnings,
    string Quality);

/// <summary>The routing provider could not deliver a route.</summary>
public sealed class RoutingException : Exception
{
    /// <summary>Creates the exception with a human readable reason.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="inner">Optional inner exception.</param>
    public RoutingException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>A request-level problem with a stable code that the endpoint maps to a status.</summary>
public sealed class PlanningException : Exception
{
    /// <summary>Creates the exception for a caller mistake or a disabled feature.</summary>
    /// <param name="code">Stable code, e.g. <c>invalid_request</c>.</param>
    /// <param name="message">Human readable explanation.</param>
    public PlanningException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Stable error code returned to the caller.</summary>
    public string Code { get; }
}

