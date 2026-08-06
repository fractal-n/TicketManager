namespace TicketManager.Application.Auth;

/// <summary>Hashes and verifies passwords. Owned by Application, implemented by Infrastructure.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Verifies a password against a stored hash. Returns false rather than throwing on a malformed
    /// stored value - that is data read from the database, so it is a boundary, not an invariant.
    /// </summary>
    bool Verify(string password, string hash);
}
