using System.Security.Cryptography;

namespace TicketManager.Infrastructure.Security;

// PBKDF2-SHA256 on the BCL alone. The iteration count and salt are encoded into the result, so
// raising the cost later leaves every existing row verifiable instead of forcing a reseed. Base64
// contains no '.', so the separator stays unambiguous for the verify that arrives with login.
public sealed class PasswordHasher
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
}
