using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Simple in-process rate limiter for the manual refresh endpoint: one refresh per vehicle per
/// <see cref="Window"/> so a UI refresh loop or a Home Assistant automation cannot hammer Toyota.
/// </summary>
public sealed class RefreshThrottle
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastRefresh = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns <see langword="true"/> when the caller must wait, and the remaining time.</summary>
    public bool TryAcquire(string vin, out TimeSpan retryAfter)
    {
        var now = DateTimeOffset.UtcNow;
        var last = _lastRefresh.GetOrAdd(vin, _ => DateTimeOffset.MinValue);

        if (now - last < Window)
        {
            retryAfter = Window - (now - last);
            return false;
        }

        _lastRefresh[vin] = now;
        retryAfter = TimeSpan.Zero;
        return true;
    }
}

/// <summary>Body of <c>POST /api/vehicles/{vin}/commands</c>.</summary>
/// <param name="Command">lock, unlock, climate_start, climate_stop or charge_now.</param>
public sealed record CommandRequest(string Command);
