using TicketManager.Domain.Users;

namespace TicketManager.Application.Users;

/// <summary>Reads users. Owned by Application, implemented by Infrastructure.</summary>
public interface IUserRepository
{
    /// <summary>
    /// Finds a user by email. Implementations must normalise the argument rather than the column:
    /// a ToLower() inside the predicate is the EF translation failure docs/ops-runbook.md names.
    /// </summary>
    Task<User?> GetByEmailAsync(string email, CancellationToken ct);

    Task<IReadOnlyList<User>> ListAsync(CancellationToken ct);
}
