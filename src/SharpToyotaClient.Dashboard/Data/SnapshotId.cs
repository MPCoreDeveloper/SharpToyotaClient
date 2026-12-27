using System.Security.Cryptography;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Generates ULID-style identifiers: a 48-bit millisecond timestamp followed by 80 bits of
/// randomness, rendered as 26 characters of Crockford base32. The ids sort chronologically as text,
/// which is exactly what the snapshot and sync-run tables need for range scans.
/// </summary>
public static class SnapshotId
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 26;
    private const int RandomLength = Length - 10;

    /// <summary>Creates a new identifier for the current UTC time.</summary>
    public static string New() => New(DateTimeOffset.UtcNow);

    /// <summary>Creates a new identifier for the given timestamp (useful in tests).</summary>
    public static string New(DateTimeOffset timestamp)
    {
        var milliseconds = timestamp.ToUnixTimeMilliseconds();

        Span<char> chars = stackalloc char[Length];
        for (var i = 0; i < 10; i++)
        {
            chars[i] = Alphabet[(int)((milliseconds >> (5 * (9 - i))) & 0x1F)];
        }

        var random = RandomNumberGenerator.GetItems<char>(Alphabet, RandomLength);
        random.CopyTo(chars[10..]);

        return new string(chars);
    }
}
