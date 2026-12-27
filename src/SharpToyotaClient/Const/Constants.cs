namespace SharpToyotaClient.Const;

/// <summary>
/// Fixed constants used by the client.
/// </summary>
/// <remarks>
/// API URLs and endpoints are no longer part of this class. They live in
/// <see cref="ToyotaApiSettings"/> so they can be overridden via configuration or DI.
/// </remarks>
public static class Constants
{
    // Client version
    public const string CLIENT_VERSION = "2.26.1";

    /// <summary>
    /// Operating-system name reported in the <c>x-osname</c> header.
    /// </summary>
    /// <remarks>
    /// Toyota's gateway started rejecting requests without this header on 2026-12-16
    /// (<c>{"detailedDescription": "Missing required field: x-osname"}</c>). The official app sends
    /// the platform it runs on; "Android" matches the reference implementation (pytoyoda).
    /// </remarks>
    public const string CLIENT_OS_NAME = "Android";

    /// <summary>Region reported in the <c>x-region</c> and <c>x-user-region</c> headers.</summary>
    public const string REGION = "EU";

    /// <summary>Brand code reported in the <c>x-brand</c> header ("T" = Toyota).</summary>
    public const string BRAND = "T";

    /// <summary>
    /// Public client identifier for the Toyota OneApp.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is <b>not</b> a credential: it is the static, publicly distributed API key that ships
    /// with the official Toyota MyT app and is present in every public open-source Toyota client
    /// (e.g. pytoyoda). It does not grant access on its own — API access is protected by the
    /// OAuth2 user login.
    /// </para>
    /// <para>
    /// SonarCloud's S6418 rule flags any identifier whose name or value looks like a credential,
    /// so this line is explicitly suppressed with justification. The key remains overridable per
    /// application via the <c>ToyotaApi:ApiKey</c> configuration section or the
    /// <c>TOYOTA_API_KEY</c> environment variable (e.g. when Toyota rotates the public key).
    /// </para>
    /// </remarks>
    public const string PUBLIC_API_KEY = "tTZipv6liF74PwMfk9Ed68AQ0bISswwf3iHQdqcF"; // NOSONAR: public OneApp client key, not a secret credential

    // Units
    public const string KILOMETERS_UNIT = "km";
    public const string MILES_UNIT = "mi";
    public const double L_TO_MPG_FACTOR = 235.215;
    public const double ML_TO_L_FACTOR = 1000.0;
    public const double ML_TO_GAL_FACTOR = 3785.0;
    public const double KM_TO_MILES_FACTOR = 0.621371192;
    public const double MILES_TO_KM_FACTOR = 1.60934;
}
