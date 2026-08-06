using TicketManager.Domain.Projects;

namespace TicketManager.Application.Projects;

/// <summary>Reads projects. Owned by Application, implemented by Infrastructure.</summary>
public interface IProjectRepository
{
    /// <summary>
    /// Finds a project by key and holds a write lock on its row until the surrounding transaction
    /// ends, so the issue-sequence read that follows cannot race another create.
    /// </summary>
    /// <remarks>
    /// <b>Only meaningful inside <c>IUnitOfWork.ExecuteInTransactionAsync</c>.</b> Called outside one,
    /// the statement commits on its own and the lock is released before the caller has done anything
    /// with the sequence — which looks identical at every call site and fails only under concurrency,
    /// where two creates receive the same key.
    /// </remarks>
    Task<Project?> GetByKeyForUpdateAsync(string key, CancellationToken ct);

    /// <summary>
    /// Finds a project by key, or null. Takes no lock, which is the whole reason it exists beside the
    /// method above: a board load has nothing to serialise against, and reusing the locking read would
    /// block every create for the duration of the board query.
    /// </summary>
    Task<Project?> GetByKeyAsync(string key, CancellationToken ct);
}
