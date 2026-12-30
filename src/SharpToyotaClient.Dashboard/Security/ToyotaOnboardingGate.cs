namespace SharpToyotaClient.Dashboard.Security;

/// <summary>
/// First-run routing rule: without Toyota credentials only the onboarding/login pages, health
/// endpoint, API endpoints and static assets stay reachable. Every other page redirects to
/// <see cref="LoginPath"/> so a fresh installation opens the Toyota login page immediately.
/// </summary>
public static class ToyotaOnboardingGate
{
    /// <summary>Route of the Toyota account login/onboarding page.</summary>
    public const string LoginPath = "/toyota-login";

    /// <summary>True when <paramref name="path"/> may be served before Toyota credentials exist.</summary>
    public static bool AllowsWithoutCredentials(PathString path)
    {
        var value = path.Value ?? "/";

        if (value.Equals(LoginPath, StringComparison.OrdinalIgnoreCase)
            || value.Equals("/login", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/unlock", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/healthz", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/error", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/not-found", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Path.HasExtension(value))
        {
            return true;
        }

        return StartsWithSegment(value, "/_blazor")
            || StartsWithSegment(value, "/_framework")
            || StartsWithSegment(value, "/_content")
            || StartsWithSegment(value, "/api")
            || StartsWithSegment(value, "/auth")
            || StartsWithSegment(value, "/preferences");
    }

    private static bool StartsWithSegment(string value, string prefix) =>
        value.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && value.Length > prefix.Length
            && value[prefix.Length] == '/');
}
