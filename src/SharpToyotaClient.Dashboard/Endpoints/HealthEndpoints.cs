using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Dashboard.Services.HomeAssistant;

namespace SharpToyotaClient.Dashboard.Endpoints;

/// <summary>Liveness and readiness endpoint used by Docker, Home Assistant and uptime checks.</summary>
public static class HealthEndpoints
{
    /// <summary>Maps <c>GET /healthz</c>; always anonymous so the container health check works.</summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/healthz", async (
            DashboardDatabase database,
            VehicleRepository vehicles,
            SyncCoordinator coordinator,
            MqttConnection mqtt,
            CancellationToken cancellationToken) =>
        {
            var locked = database.IsLocked;
            var healthy = await database.ProbeAsync(cancellationToken).ConfigureAwait(false);
            var vehicleCount = healthy && !locked
                ? await vehicles.CountAsync(cancellationToken).ConfigureAwait(false)
                : 0;
            var last = coordinator.LastResult;

            var status = locked
                ? "locked"
                : !healthy
                    ? "unhealthy"
                    : last is null || last.Succeeded ? "healthy" : "degraded";

            var payload = new
            {
                status,
                database = healthy && !locked,
                locked,
                masterKey = database.KeyOrigin.ToString(),
                vehicles = vehicleCount,
                lastSyncUtc = last?.CompletedUtc,
                lastSyncSucceeded = last?.Succeeded,
                lastSyncMessage = last?.Message,
                mqtt = mqtt.Status,
            };

            // A locked-but-healthy process must not fail the container health check.
            var statusCode = locked || healthy
                ? StatusCodes.Status200OK
                : StatusCodes.Status503ServiceUnavailable;

            return Results.Json(payload, statusCode: statusCode);
        }).AllowAnonymous();

        return endpoints;
    }
}
