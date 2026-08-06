using System.Security.Cryptography;
using TicketManager.Application.Auth;

namespace TicketManager.Infrastructure.Security;

// PBKDF2-SHA256 on the BCL alone. The iteration count and salt are encoded into the result, so
// raising the cost later leaves every existing row verifiable instead of forcing a reseed. Base64
// contains no '.', so the separator is unambiguous.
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
        // Every field is read back from the stored value rather than from the constants above. That
        // is the whole point of encoding them: raise Iterations tomorrow and rows written today
        // still verify, because this re-derives at the cost they were written with.
        var parts = hash.Split('.');

        if (
            parts.Length != 3
            || !int.TryParse(parts[0], out var iterations)
            || iterations <= 0
            || !TryFromBase64(parts[1], out var salt)
            || !TryFromBase64(parts[2], out var expected)
        )
        {
            // A malformed stored hash is corrupt data, not a caller error - it can only arrive from
            // the database. Returning false denies the login and leaves the row for a human, where
            // throwing would turn one bad row into a 500 on a path that has a correct answer.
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
        // Convert.FromBase64String throws on malformed input, and this runs on unvalidated stored
        // data, so the Try form keeps the branch above a plain boolean rather than a catch.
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
