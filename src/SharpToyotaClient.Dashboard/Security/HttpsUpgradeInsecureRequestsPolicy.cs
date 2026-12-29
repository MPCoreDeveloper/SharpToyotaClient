using SafeWebCore.Abstractions;

namespace SharpToyotaClient.Dashboard.Security;

/// <summary>
/// Adds <c>upgrade-insecure-requests</c> to the CSP only on HTTPS responses.
/// </summary>
/// <remarks>
/// On plain HTTP (a standalone Docker container without TLS or a reverse proxy) the directive
/// would rewrite the app's own scripts, styles and SignalR requests to <c>https://</c> and break
/// the UI. HTTPS requests, including those terminating TLS at Home Assistant ingress or a reverse
/// proxy that sets <c>X-Forwarded-Proto</c>, still get the directive. Forwarded headers are
/// processed before SafeWebCore, so <see cref="HttpRequest.IsHttps"/> reflects the original scheme.
/// </remarks>
public sealed class HttpsUpgradeInsecureRequestsPolicy : IHeaderPolicy
{
    private const string Directive = "upgrade-insecure-requests";

    private static readonly string[] CspHeaders =
    [
        "Content-Security-Policy",
        "Content-Security-Policy-Report-Only",
    ];

    /// <inheritdoc />
    public void Apply(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (!response.HttpContext.Request.IsHttps)
        {
            return;
        }

        foreach (var header in CspHeaders)
        {
            var value = response.Headers[header].ToString();
            if (string.IsNullOrWhiteSpace(value)
                || value.Contains(Directive, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            response.Headers[header] = $"{value}; {Directive}";
        }
    }
}
