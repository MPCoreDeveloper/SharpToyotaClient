using System.Security.Cryptography;
using System.Text;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Encrypts individual secret values (API passwords) with AES-256-GCM using a key derived from the
/// database master password.
/// </summary>
/// <remarks>
/// <para>
/// The SharpCoreDB file is already encrypted at rest. This class adds defence in depth: a row that is
/// copied out of a running dashboard (or exported from the store) is still ciphertext, because the key
/// only exists in memory after the master password has been entered.
/// </para>
/// <para>
/// Payload format (base64): <c>v1</c> | 12-byte nonce | 16-byte tag | ciphertext.
/// The salt lives in <c>app_settings</c> (<see cref="SaltSettingKey"/>); the key is derived with
/// PBKDF2-SHA256 and 210 000 iterations.
/// </para>
/// </remarks>
public static class SecretProtector
{
    /// <summary>Setting key that stores the per-install PBKDF2 salt (base64).</summary>
    public const string SaltSettingKey = "secrets.salt";

    private const byte Version = 1;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 210_000;

    /// <summary>Creates a new random salt.</summary>
    public static byte[] CreateSalt() => RandomNumberGenerator.GetBytes(SaltSize);

    /// <summary>Derives the AES key from the master password and the stored salt.</summary>
    public static byte[] DeriveKey(string masterPassword, byte[] salt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(masterPassword);
        ArgumentNullException.ThrowIfNull(salt);

        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(masterPassword),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);
    }

    /// <summary>Encrypts <paramref name="plaintext"/> and returns a base64 payload.</summary>
    public static string Protect(string plaintext, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ValidateKey(key);

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        var payload = new byte[1 + NonceSize + TagSize + ciphertext.Length];
        payload[0] = Version;
        nonce.CopyTo(payload.AsSpan(1, NonceSize));
        tag.CopyTo(payload.AsSpan(1 + NonceSize, TagSize));
        ciphertext.CopyTo(payload.AsSpan(1 + NonceSize + TagSize));

        return Convert.ToBase64String(payload);
    }

    /// <summary>Decrypts a payload produced by <see cref="Protect"/>.</summary>
    /// <exception cref="CryptographicException">The payload was tampered with or the key is wrong.</exception>
    public static string Unprotect(string payload, byte[] key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        ValidateKey(key);

        var bytes = Convert.FromBase64String(payload);
        if (bytes.Length < 1 + NonceSize + TagSize || bytes[0] != Version)
        {
            throw new CryptographicException("Unsupported secret payload.");
        }

        var nonce = bytes.AsSpan(1, NonceSize);
        var tag = bytes.AsSpan(1 + NonceSize, TagSize);
        var ciphertext = bytes.AsSpan(1 + NonceSize + TagSize);

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintext);

        return Encoding.UTF8.GetString(plaintext);
    }

    private static void ValidateKey(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (key.Length != KeySize)
        {
            throw new ArgumentException($"The key must be {KeySize} bytes.", nameof(key));
        }
    }
}
