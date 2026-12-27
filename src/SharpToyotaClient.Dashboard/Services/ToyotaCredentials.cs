namespace SharpToyotaClient.Dashboard.Services;

/// <summary>Where an effective credential came from.</summary>
public enum CredentialSource
{
    /// <summary>Saved in the dashboard (encrypted SharpCoreDB).</summary>
    Dashboard,

    /// <summary>Environment variable.</summary>
    Environment,

    /// <summary>Configuration / Home Assistant add-on option.</summary>
    Configuration,

    /// <summary>Development credential folder (<c>TOYOTA_CREDENTIALS_DIR</c>).</summary>
    DevelopmentFolder,

    /// <summary>Nothing configured.</summary>
    None,
}

/// <summary>A resolved Toyota account credential.</summary>
/// <param name="Username">Account e-mail.</param>
/// <param name="Password">Account password (never logged or rendered).</param>
/// <param name="Source">Where the pair came from.</param>
public sealed record ToyotaCredentials(string Username, string Password, CredentialSource Source)
{
    /// <summary>A fingerprint used to decide whether a client must be rebuilt.</summary>
    public string Fingerprint => $"{Username}\u001f{Password}";
}
