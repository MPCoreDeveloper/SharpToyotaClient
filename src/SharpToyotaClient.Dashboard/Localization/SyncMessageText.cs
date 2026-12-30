namespace SharpToyotaClient.Dashboard.Localization;

/// <summary>Maps the stable sync-result messages to the selected UI language.</summary>
public static class SyncMessageText
{
    /// <summary>Formats a successful cycle result with correctly pluralized snapshot and trip units.</summary>
    /// <param name="localizer">Active catalog.</param>
    /// <param name="snapshots">Stored snapshot count.</param>
    /// <param name="trips">Upserted trip count.</param>
    public static string FormatFinished(DashboardLocalizer localizer, int snapshots, int trips)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        var snapshotUnit = localizer[snapshots == 1 ? "home.snapshotOne" : "home.snapshotMany"];
        var tripUnit = localizer[trips == 1 ? "home.tripOne" : "home.tripMany"];
        return localizer.Format("home.syncFinishedCounted", snapshots, snapshotUnit, trips, tripUnit);
    }

    /// <summary>Translates a known sync diagnostic; unknown provider errors stay verbatim.</summary>
    public static string Localize(DashboardLocalizer localizer, string? message)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        return message.Trim() switch
        {
            "A sync cycle is already running." => localizer["sync.alreadyRunning"],
            "The database is locked. Enter the master password on /unlock to continue." => localizer["sync.databaseLocked"],
            "Toyota credentials are not configured. Save them in Settings or set TOYOTA_USERNAME/TOYOTA_PASSWORD." => localizer["sync.credentialsMissing"],
            "The Toyota account returned no vehicles." => localizer["sync.noVehicles"],
            "The Toyota API returned no usable values for this vehicle." => localizer["sync.noUsableValues"],
            "Cancelled" => localizer["sync.cancelled"],
            _ => message,
        };
    }
}
