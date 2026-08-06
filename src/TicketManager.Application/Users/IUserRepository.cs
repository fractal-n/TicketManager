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

    /// <summary>
    /// Whether a user id exists. Assignment checks this so an unknown assignee is a <c>404</c> naming
    /// the user, rather than the <c>assignee_id</c> foreign key rejecting the insert and surfacing as
    /// an unhandled <c>500</c>.
    /// </summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
}
