using System.Security.Cryptography;
using TicketManager.Application.Auth;

namespace TicketManager.Infrastructure.Security;

// PBKDF2-SHA256: iteration count and salt are encoded into the result, so raising the cost later
// leaves existing rows verifiable instead of forcing a reseed. Base64 has no '.', so it's unambiguous.
public sealed class PasswordHasher : IPasswordHasher
{
    private const int Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            HashBytes
        );

        return string.Join(
            '.',
            Iterations,
            Convert.ToBase64String(salt),
            Convert.ToBase64String(hash)
        );
    }

    public bool Verify(string password, string hash)
    {
        // Every field reads back from the stored value, not the constants above: raise Iterations
        // tomorrow and rows written today still verify at the cost they were written with.
        var parts = hash.Split('.');

        if (
            parts.Length != 3
            || !int.TryParse(parts[0], out var iterations)
            || iterations <= 0
            || !TryFromBase64(parts[1], out var salt)
            || !TryFromBase64(parts[2], out var expected)
        )
        {
            // A malformed hash is corrupt data, not a caller error - it can only come from the
            // database. Returning false denies the login instead of turning one bad row into a 500.
            return false;
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expected.Length
        );

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static bool TryFromBase64(string value, out byte[] bytes)
    {
        // Try form, not Convert.FromBase64String: this runs on unvalidated stored data, and a plain
        // boolean here beats a catch.
        var buffer = new byte[(value.Length * 3 / 4) + 3];

        if (Convert.TryFromBase64String(value, buffer, out var written) && written > 0)
        {
            bytes = buffer[..written];
            return true;
        }

        bytes = [];
        return false;
    }
}
