using System.Security.Cryptography;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Where the master password came from.</summary>
public enum MasterKeyOrigin
{
    /// <summary><c>SHARPCOREDB_PASSWORD</c> (environment variable).</summary>
    Environment,

    /// <summary>Home Assistant add-on option <c>database_password</c> (or configuration).</summary>
    Configuration,

    /// <summary>Read from <c>&lt;data&gt;/master.key</c>.</summary>
    KeyFile,

    /// <summary>Generated on first start and written to <c>&lt;data&gt;/master.key</c>.</summary>
    GeneratedKeyFile,

    /// <summary>No password available: the database stays locked until the user enters it.</summary>
    Missing,
}

/// <summary>The resolved master password and where it came from.</summary>
/// <param name="Password">The password, or <see langword="null"/> when nothing could be resolved.</param>
/// <param name="Origin">Source of the password.</param>
/// <param name="KeyFilePath">Path of the key file that may hold the password.</param>
public sealed record MasterKeyResolution(string? Password, MasterKeyOrigin Origin, string KeyFilePath)
{
    /// <summary>True when a password is available.</summary>
    public bool IsResolved => !string.IsNullOrEmpty(Password);

    /// <summary>Human readable description for logs and the Settings page (never the password).</summary>
    public string Describe() => Origin switch
    {
        MasterKeyOrigin.Environment => "SHARPCOREDB_PASSWORD environment variable",
        MasterKeyOrigin.Configuration => "configuration / add-on option database_password",
        MasterKeyOrigin.KeyFile => $"key file {KeyFilePath}",
        MasterKeyOrigin.GeneratedKeyFile => $"generated key file {KeyFilePath}",
        _ => "not available",
    };
}

/// <summary>
/// Decides which master password opens the SharpCoreDB file.
/// </summary>
/// <remarks>
/// Order: <c>SHARPCOREDB_PASSWORD</c> → configuration/add-on option → <c>&lt;data&gt;/master.key</c> →
/// generate a random key file (only when no database exists yet) → locked (ask the user).
/// A generated key file is written with owner-only permissions; it is a deliberate trade-off for
/// zero-config installs and is reported in the UI.
/// </remarks>
public static class MasterKeyResolver
{
    /// <summary>Default key file name inside the data directory.</summary>
    public const string DefaultKeyFileName = "master.key";

    /// <summary>Resolves the master password for a start-up.</summary>
    /// <param name="keyFilePath">Full path of the key file.</param>
    /// <param name="configuredPassword">Password from environment/configuration (already merged).</param>
    /// <param name="configuredFromEnvironment">True when <paramref name="configuredPassword"/> came from the environment variable.</param>
    /// <param name="databaseExists">Whether the encrypted database file already exists.</param>
    /// <param name="allowGeneration">Whether a key file may be generated.</param>
    public static MasterKeyResolution Resolve(
        string keyFilePath,
        string? configuredPassword,
        bool configuredFromEnvironment,
        bool databaseExists,
        bool allowGeneration = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFilePath);

        if (!string.IsNullOrWhiteSpace(configuredPassword))
        {
            return new MasterKeyResolution(
                configuredPassword,
                configuredFromEnvironment ? MasterKeyOrigin.Environment : MasterKeyOrigin.Configuration,
                keyFilePath);
        }

        var fromFile = ReadKeyFile(keyFilePath);
        if (!string.IsNullOrWhiteSpace(fromFile))
        {
            return new MasterKeyResolution(fromFile, MasterKeyOrigin.KeyFile, keyFilePath);
        }

        if (!databaseExists && allowGeneration)
        {
            var generated = Generate();
            WriteKeyFile(keyFilePath, generated);
            return new MasterKeyResolution(generated, MasterKeyOrigin.GeneratedKeyFile, keyFilePath);
        }

        return new MasterKeyResolution(null, MasterKeyOrigin.Missing, keyFilePath);
    }

    /// <summary>Reads the key file; returns <see langword="null"/> when it is missing or unreadable.</summary>
    public static string? ReadKeyFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the key file with owner-only permissions and returns <see langword="true"/> on success.</summary>
    public static bool WriteKeyFile(string path, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, password);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Creates a 256-bit random password (base64).</summary>
    public static string Generate() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
