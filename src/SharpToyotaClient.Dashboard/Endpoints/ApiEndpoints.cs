using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Endpoints;

/// <summary>The read-only JSON API and the command endpoints, documented in the feature contract.</summary>
public static class ApiEndpoints
{
    /// <summary>Maps every <c>/api</c> route.</summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="requiresAuthentication">True when a dashboard password is configured.</param>
    public static IEndpointRouteBuilder MapDashboardApi(
        this IEndpointRouteBuilder endpoints,
        bool requiresAuthentication)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var api = endpoints.MapGroup("/api");
        if (requiresAuthentication)
        {
            api.RequireAuthorization();
        }

        api.MapGet("/vehicles", async (VehicleRepository vehicles, CancellationToken cancellationToken) =>
        {
            var list = await vehicles.GetAllAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(list.Select(vehicle => new
            {
                vehicle.Vin,
                vehicle.Nickname,
                vehicle.Model,
                vehicle.Year,
                vehicle.IsElectric,
                vehicle.SupportsClimate,
                vehicle.SupportsRemoteLock,
                vehicle.LastSeenUtc,
            }));
        });

        api.MapGet("/vehicles/{vin}/latest", async (
            string vin,
            VehicleRepository vehicles,
            SnapshotRepository snapshots,
            CancellationToken cancellationToken) =>
        {
            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            var snapshot = await snapshots.GetLatestAsync(vin, cancellationToken).ConfigureAwait(false);
            return snapshot is null
                ? Error(StatusCodes.Status404NotFound, "no_data", "No snapshot stored yet for this vehicle.")
                : Results.Ok(new
                {
                    snapshot.Vin,
                    snapshot.CapturedUtc,
                    snapshot.StoredUtc,
                    snapshot.Source,
                    snapshot.BatteryLevel,
                    snapshot.EvRangeKm,
                    snapshot.OdometerKm,
                    snapshot.ChargingStatus,
                    snapshot.MinutesToFull,
                    snapshot.ClimateOn,
                    snapshot.ClimateTargetC,
                    snapshot.Locked,
                    snapshot.OpenDoors,
                    snapshot.OpenWindows,
                    snapshot.Latitude,
                    snapshot.Longitude,
                    snapshot.LocationName,
                });
        });

        api.MapGet("/vehicles/{vin}/trips", async (
            string vin,
            DateOnly? from,
            DateOnly? to,
            int? limit,
            EvAnalyticsService analytics,
            IOptions<DashboardOptions> options,
            CancellationToken cancellationToken) =>
        {
            var (fromUtc, toUtc) = ResolveRange(from, to);
            var max = Math.Clamp(limit ?? 100, 1, options.Value.MaxTripsPerQuery);
            var list = await analytics
                .GetTripsWithEnergyAsync(vin, fromUtc, toUtc, max, cancellationToken)
                .ConfigureAwait(false);
            var totals = TripRepository.Summarise(list);
            var energy = Math.Round(list.Sum(trip => trip.EnergyKwh ?? 0), 2);

            return Results.Ok(new
            {
                vin,
                count = list.Count,
                totalDistanceKm = totals.DistanceKm,
                totalDurationMinutes = totals.DurationMinutes,
                totalEnergyKwh = energy,
                kwhPer100Km = totals.DistanceKm > 0 ? Math.Round(energy / totals.DistanceKm * 100, 1) : 0,
                trips = list,
            });
        });

        api.MapGet("/vehicles/{vin}/trips.csv", async (
            string vin,
            DateOnly? from,
            DateOnly? to,
            EvAnalyticsService analytics,
            IOptions<DashboardOptions> options,
            CancellationToken cancellationToken) =>
        {
            var (fromUtc, toUtc) = ResolveRange(from, to);
            var list = await analytics
                .GetTripsWithEnergyAsync(vin, fromUtc, toUtc, options.Value.MaxTripsPerQuery, cancellationToken)
                .ConfigureAwait(false);

            var csv = CsvExporter.ToCsv(list);
            var fileName = $"trips-{vin}-{DateTime.UtcNow:yyyyMMdd}.csv";

            return Results.File(
                System.Text.Encoding.UTF8.GetBytes(csv),
                "text/csv; charset=utf-8",
                fileName);
        });

        api.MapGet("/vehicles/{vin}/energy", async (
            string vin,
            int? days,
            EvAnalyticsService analytics,
            CancellationToken cancellationToken) =>
        {
            var report = await analytics
                .BuildReportAsync(vin, days ?? 30, refresh: false, cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(new
            {
                report.Vin,
                report.FromUtc,
                report.ToUtc,
                report.Parameters,
                report.Summary,
                report.Budget,
                report.TemperatureBuckets,
                report.SpeedBuckets,
                report.Daily,
                report.Sessions,
            });
        });

        api.MapGet("/vehicles/{vin}/charging/sessions", async (
            string vin,
            int? days,
            int? limit,
            EvAnalyticsService analytics,
            CancellationToken cancellationToken) =>
        {
            var report = await analytics
                .BuildReportAsync(vin, days ?? 90, refresh: false, cancellationToken)
                .ConfigureAwait(false);

            var sessions = report.Sessions;
            if (limit is > 0)
            {
                sessions = sessions.Take(limit.Value).ToList();
            }

            return Results.Ok(new { vin, count = sessions.Count, sessions });
        });

        api.MapPost("/vehicles/{vin}/charging/{sessionId}/meter", async (
            string sessionId,
            SessionMeterRequest request,
            EvAnalyticsService analytics,
            CancellationToken cancellationToken) =>
        {
            try
            {
                await analytics.SetSessionMeterAsync(sessionId, request.MeterKwh, cancellationToken).ConfigureAwait(false);
                return Results.Accepted(value: new { sessionId, meterKwh = request.MeterKwh });
            }
            catch (InvalidOperationException ex)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", ex.Message);
            }
        });

        api.MapGet("/vehicles/{vin}/charging/{sessionId}/curve", async (
            string sessionId,
            EvAnalyticsService analytics,
            CancellationToken cancellationToken) =>
        {
            var points = await analytics.GetSessionCurveAsync(sessionId, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { sessionId, count = points.Count, points });
        });

        api.MapPost("/vehicles/{vin}/energy/charger", async (
            string vin,
            ChargerEnergyRequest request,
            EvAnalyticsService analytics,
            CancellationToken cancellationToken) =>
        {
            if (request.Kwh < 0)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_kwh", "A meter reading cannot be negative.");
            }

            var source = string.IsNullOrWhiteSpace(request.Source) ? "charger" : request.Source!;
            await analytics.AddMeterReadingAsync(vin, request.Kwh, source, cancellationToken).ConfigureAwait(false);
            return Results.Accepted(value: new { vin, request.Kwh, source });
        });

        api.MapPost("/vehicles/{vin}/energy/ambient", async (
            string vin,
            AmbientTemperatureRequest request,
            EvAnalyticsService analytics,
            CancellationToken cancellationToken) =>
        {
            try
            {
                await analytics.AddAmbientTemperatureAsync(vin, request.TempC, cancellationToken: cancellationToken).ConfigureAwait(false);
                return Results.Accepted(value: new { vin, request.TempC });
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_temperature", ex.Message);
            }
        });

        api.MapPost("/vehicles/{vin}/refresh", async (
            string vin,
            bool? wake,
            SyncCoordinator coordinator,
            RefreshThrottle throttle,
            CancellationToken cancellationToken) =>
        {
            if (!throttle.TryAcquire(vin, out var retryAfter))
            {
                return Results.Json(
                    new
                    {
                        error = "rate_limited",
                        message = $"Refresh already requested; try again in {Math.Ceiling(retryAfter.TotalSeconds)}s.",
                    },
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            try
            {
                var snapshot = await coordinator
                    .RefreshVehicleAsync(vin, wake ?? false, cancellationToken)
                    .ConfigureAwait(false);

                return snapshot is null
                    ? Error(StatusCodes.Status404NotFound, "no_data", "The vehicle returned no usable data.")
                    : Results.Ok(snapshot);
            }
            catch (Exception ex)
            {
                return Error(StatusCodes.Status502BadGateway, "upstream_failed", ex.Message);
            }
        });

        api.MapPost("/vehicles/{vin}/commands", async (
            string vin,
            CommandRequest request,
            VehicleCommandService commands,
            CancellationToken cancellationToken) =>
        {
            if (!commands.IsEnabled)
            {
                return Error(
                    StatusCodes.Status403Forbidden,
                    "forbidden",
                    "Remote commands are disabled (ENABLE_REMOTE_COMMANDS=false).");
            }

            if (!TryParseCommand(request.Command, out var command))
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_command", $"Unknown command '{request.Command}'.");
            }

            var outcome = await commands.ExecuteAsync(vin, command, cancellationToken).ConfigureAwait(false);

            return outcome.Status switch
            {
                "ok" => Results.Accepted(value: new { accepted = true, message = outcome.Message }),
                "disabled" => Error(StatusCodes.Status403Forbidden, "forbidden", outcome.Message),
                _ => Error(StatusCodes.Status502BadGateway, "command_failed", outcome.Message),
            };
        });

        // Route planner (spec 003): the plan is a pure calculation on demand, nothing is stored.
        api.MapPost("/vehicles/{vin}/plan", async (
            string vin,
            RoutePlanRequest? request,
            VehicleRepository vehicles,
            RoutePlannerService planner,
            CancellationToken cancellationToken) =>
        {
            if (request is null)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_request", "A JSON body is required.");
            }

            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            try
            {
                var plan = await planner.PlanAsync(vehicle, request, cancellationToken).ConfigureAwait(false);
                return Results.Ok(plan);
            }
            catch (PlanningException ex)
            {
                return Error(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
            }
            catch (RoutingException ex)
            {
                return Error(StatusCodes.Status502BadGateway, "routing_unavailable", ex.Message);
            }
        });

        api.MapGet("/planning/providers", (
            RoutingProviderRegistry routing,
            IOptions<PlanningOptions> planningOptions) =>
            Results.Ok(new
            {
                active = routing.ActiveKey,
                providers = routing.Status(),
                cacheMinutes = planningOptions.Value.CacheMinutes,
            }));

        // Self-calibration (phase 4): readiness, fit and reset of the per-vehicle route model.
        api.MapGet("/vehicles/{vin}/calibration", async (
            string vin,
            VehicleRepository vehicles,
            RouteCalibrationService calibration,
            CancellationToken cancellationToken) =>
        {
            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            var model = await calibration.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            var readiness = await calibration.GetReadinessAsync(vin, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { vin, model, readiness });
        });

        api.MapPost("/vehicles/{vin}/calibration/fit", async (
            string vin,
            VehicleRepository vehicles,
            RouteCalibrationService calibration,
            CancellationToken cancellationToken) =>
        {
            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            try
            {
                var model = await calibration.FitAsync(vin, cancellationToken).ConfigureAwait(false);
                return Results.Ok(model);
            }
            catch (PlanningException ex)
            {
                return Error(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
            }
        });

        api.MapPost("/vehicles/{vin}/calibration/reset", async (
            string vin,
            VehicleRepository vehicles,
            RouteCalibrationService calibration,
            CancellationToken cancellationToken) =>
        {
            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            await calibration.ResetAsync(vin, cancellationToken).ConfigureAwait(false);
            return Results.NoContent();
        });

        // Vector engine (dogfood): rebuild the per-trip feature vectors and the HNSW index.
        api.MapPost("/vehicles/{vin}/trips/vectors/refresh", async (
            string vin,
            VehicleRepository vehicles,
            TripSimilarityService similarity,
            CancellationToken cancellationToken) =>
        {
            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            var (count, indexed) = await similarity.RefreshAsync(vin, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { vin, vectors = count, indexed, windowDays = TripSimilarityService.WindowDays });
        });

        // Vector engine (dogfood): the trips that most resemble one trip.
        api.MapGet("/vehicles/{vin}/trips/{tripId}/similar", async (
            string vin,
            string tripId,
            int? limit,
            VehicleRepository vehicles,
            TripSimilarityService similarity,
            CancellationToken cancellationToken) =>
        {
            var vehicle = await vehicles.GetAsync(vin, cancellationToken).ConfigureAwait(false);
            if (vehicle is null)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", $"Vehicle {vin} is unknown.");
            }

            try
            {
                var matches = await similarity
                    .FindSimilarAsync(vin, tripId, Math.Clamp(limit ?? 5, 1, 20), cancellationToken)
                    .ConfigureAwait(false);

                return Results.Ok(new
                {
                    vin,
                    tripId,
                    count = matches.Count,
                    similar = matches.Select(match => new
                    {
                        tripId = match.Trip.TripId,
                        startedUtc = match.Trip.StartedUtc,
                        distanceKm = Math.Round(match.Trip.DistanceKm, 1),
                        durationMinutes = match.Trip.DurationMinutes,
                        avgSpeedKmh = match.Trip.AvgSpeedKmh,
                        kwhPer100Km = match.Trip.KwhPer100Km,
                        similarity = match.Similarity,
                    }),
                });
            }
            catch (ArgumentException ex)
            {
                return Error(StatusCodes.Status404NotFound, "not_found", ex.Message);
            }
        });

        return endpoints;
    }

    private static (DateTimeOffset From, DateTimeOffset To) ResolveRange(DateOnly? from, DateOnly? to)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? today.AddDays(-30);
        var end = to ?? today;

        if (end < start)
        {
            (start, end) = (end, start);
        }

        return (
            new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(end.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero));
    }

    private static bool TryParseCommand(string? value, out VehicleCommand command)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "lock":
                command = VehicleCommand.Lock;
                return true;
            case "unlock":
                command = VehicleCommand.Unlock;
                return true;
            case "climate_start" or "climate-on" or "climate_on":
                command = VehicleCommand.ClimateStart;
                return true;
            case "climate_stop" or "climate-off" or "climate_off":
                command = VehicleCommand.ClimateStop;
                return true;
            case "charge_now" or "charge-now":
                command = VehicleCommand.ChargeNow;
                return true;
            default:
                command = default;
                return false;
        }
    }

    private static IResult Error(int statusCode, string error, string message) =>
        Results.Json(new { error, message }, statusCode: statusCode);
}

/// <summary>Body of <c>POST /api/vehicles/{vin}/charging/{sessionId}/meter</c>.</summary>
/// <param name="MeterKwh">Energy taken from the charger for that session, in kWh.</param>
public sealed record SessionMeterRequest(double MeterKwh);

/// <summary>Body of <c>POST /api/vehicles/{vin}/energy/charger</c>.</summary>
/// <param name="Kwh">Cumulative charger counter value in kWh.</param>
/// <param name="Source">Optional counter name (defaults to <c>charger</c>).</param>
public sealed record ChargerEnergyRequest(double Kwh, string? Source = null);

/// <summary>Body of <c>POST /api/vehicles/{vin}/energy/ambient</c>.</summary>
/// <param name="TempC">Ambient temperature in degrees Celsius.</param>
public sealed record AmbientTemperatureRequest(double TempC);
