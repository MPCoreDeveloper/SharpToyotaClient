namespace SharpToyotaClient.Dashboard.Security;

/// <summary>
/// Applies the path prefix that Home Assistant ingress and reverse proxies put in front of the app.
/// </summary>
/// <remarks>
/// Home Assistant serves apps below <c>/api/hassio_ingress/&lt;token&gt;/</c> and forwards the
/// original prefix in <c>X-Forwarded-Prefix</c> (Home Assistant 2026.12+) or the older
/// <c>X-Ingress-Path</c> header. The proxy normally strips the prefix before forwarding the request,
/// but some proxies leave it in <see cref="HttpRequest.Path"/>. This helper handles both forms so
/// relative links, Blazor's <c>&lt;base&gt;</c> element and redirects stay below the ingress URL.
/// </remarks>
public static class IngressPath
{
    /// <summary>Current Home Assistant/reverse-proxy prefix header.</summary>
    public const string ForwardedPrefixHeader = "X-Forwarded-Prefix";

    /// <summary>Legacy Home Assistant ingress header, supported until Home Assistant 2027.12.</summary>
    public const string LegacyIngressPathHeader = "X-Ingress-Path";

    /// <summary>Applies the header to the request, if a valid prefix is present.</summary>
    public static void Apply(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.PathBase.HasValue)
        {
            return;
        }

        var candidate = ReadHeader(request, ForwardedPrefixHeader)
            ?? ReadHeader(request, LegacyIngressPathHeader);

        if (!TryNormalize(candidate, out var pathBase))
        {
            return;
        }

        // The Home Assistant Supervisor strips the prefix before proxying. Other reverse proxies
        // sometimes leave it on the path; strip it here so endpoint routing keeps working in both
        // cases.
        if (request.Path.StartsWithSegments(pathBase, out var remaining))
        {
            request.Path = remaining;
        }

        request.PathBase = pathBase;
    }

    /// <summary>Combines a root-relative application path with the current request path base.</summary>
    public static string Combine(HttpRequest request, string path)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var prefix = request.PathBase.Value;
        if (string.IsNullOrEmpty(prefix))
        {
            return path;
        }

        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (path.Length == prefix.Length || path[prefix.Length] == '/'))
        {
            return path;
        }

        return prefix + (path.StartsWith('/') ? path : "/" + path);
    }

    /// <summary>Validates and normalizes an ingress prefix.</summary>
    public static bool TryNormalize(string? candidate, out PathString pathBase)
    {
        pathBase = default;

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var value = candidate.Trim();
        if (!value.StartsWith('/')
            || value.StartsWith("//", StringComparison.Ordinal)
            || value.Contains('?', StringComparison.Ordinal)
            || value.Contains('#', StringComparison.Ordinal)
            || value.Contains('\\', StringComparison.Ordinal)
            || value.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(segment => segment == ".."))
        {
            return false;
        }

        value = value.TrimEnd('/');
        if (value.Length == 0)
        {
            return false;
        }

        pathBase = new PathString(value);
        return true;
    }

    private static string? ReadHeader(HttpRequest request, string name) =>
        request.Headers.TryGetValue(name, out var values) && values.Count > 0
            ? values[0]
            : null;
}
