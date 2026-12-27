using System.Security.Cryptography;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>AES-GCM secret protection and master-key resolution.</summary>
public sealed class SecretAndMasterKeyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "toyota-tests", Guid.NewGuid().ToString("N"));

    public SecretAndMasterKeyTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    [Fact]
    public void Protected_values_round_trip_and_are_not_plaintext()
    {
        var salt = SecretProtector.CreateSalt();
        var key = SecretProtector.DeriveKey("master-password", salt);

        var payload = SecretProtector.Protect("my-toyota-password", key);

        Assert.DoesNotContain("my-toyota-password", payload, StringComparison.Ordinal);
        Assert.Equal("my-toyota-password", SecretProtector.Unprotect(payload, key));
    }

    [Fact]
    public void Different_salts_produce_different_keys_and_fail_to_decrypt()
    {
        var firstKey = SecretProtector.DeriveKey("master-password", SecretProtector.CreateSalt());
        var secondKey = SecretProtector.DeriveKey("master-password", SecretProtector.CreateSalt());

        var payload = SecretProtector.Protect("secret", firstKey);

        Assert.ThrowsAny<CryptographicException>(() => SecretProtector.Unprotect(payload, secondKey));
    }

    [Fact]
    public void Tampered_payloads_are_rejected()
    {
        var key = SecretProtector.DeriveKey("master-password", SecretProtector.CreateSalt());
        var payload = SecretProtector.Protect("secret", key);

        var bytes = Convert.FromBase64String(payload);
        bytes[^1] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => SecretProtector.Unprotect(Convert.ToBase64String(bytes), key));
    }

    [Fact]
    public void Nonces_are_unique_for_equal_plaintext()
    {
        var key = SecretProtector.DeriveKey("master-password", SecretProtector.CreateSalt());

        Assert.NotEqual(SecretProtector.Protect("same", key), SecretProtector.Protect("same", key));
    }

    [Fact]
    public void Configured_password_wins_over_the_key_file()
    {
        var keyPath = Path.Combine(_directory, "master.key");
        MasterKeyResolver.WriteKeyFile(keyPath, "from-file");

        var resolution = MasterKeyResolver.Resolve(keyPath, "from-env", configuredFromEnvironment: true, databaseExists: true);

        Assert.Equal("from-env", resolution.Password);
        Assert.Equal(MasterKeyOrigin.Environment, resolution.Origin);
    }

    [Fact]
    public void Key_file_is_used_when_no_password_is_configured()
    {
        var keyPath = Path.Combine(_directory, "master.key");
        Assert.True(MasterKeyResolver.WriteKeyFile(keyPath, "from-file"));

        var resolution = MasterKeyResolver.Resolve(keyPath, null, configuredFromEnvironment: false, databaseExists: true);

        Assert.Equal("from-file", resolution.Password);
        Assert.Equal(MasterKeyOrigin.KeyFile, resolution.Origin);
    }

    [Fact]
    public void A_generated_key_file_is_written_when_the_database_is_new()
    {
        var keyPath = Path.Combine(_directory, "master.key");

        var resolution = MasterKeyResolver.Resolve(keyPath, null, configuredFromEnvironment: false, databaseExists: false);

        Assert.True(resolution.IsResolved);
        Assert.Equal(MasterKeyOrigin.GeneratedKeyFile, resolution.Origin);
        Assert.True(File.Exists(keyPath));
        Assert.Equal(resolution.Password, File.ReadAllText(keyPath));
        Assert.True(resolution.Password!.Length >= 40);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(keyPath));
        }
    }

    [Fact]
    public void An_existing_database_without_any_password_stays_locked()
    {
        var keyPath = Path.Combine(_directory, "master.key");

        var resolution = MasterKeyResolver.Resolve(keyPath, null, configuredFromEnvironment: false, databaseExists: true);

        Assert.False(resolution.IsResolved);
        Assert.Equal(MasterKeyOrigin.Missing, resolution.Origin);
        Assert.False(File.Exists(keyPath));
    }

    [Fact]
    public void Generation_can_be_disabled()
    {
        var keyPath = Path.Combine(_directory, "master.key");

        var resolution = MasterKeyResolver.Resolve(
            keyPath, null, configuredFromEnvironment: false, databaseExists: false, allowGeneration: false);

        Assert.False(resolution.IsResolved);
        Assert.False(File.Exists(keyPath));
    }
}
