namespace TicketManager.Application.Common;

/// <summary>Persists what a service changed. Owned by Application, implemented by Infrastructure.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);

    /// <summary>
    /// Runs <paramref name="work"/> inside one database transaction, committing when it returns and
    /// rolling back when it throws.
    /// </summary>
    /// <remarks>
    /// Creating an issue is the only caller, and it needs this rather than a bare
    /// <see cref="SaveChangesAsync"/> because the project row has to stay locked from the moment its
    /// sequence is read until the increment is written — see
    /// <c>IProjectRepository.GetByKeyForUpdateAsync</c>. Rolling back matters as much as committing:
    /// a hierarchy violation throws after <c>Project.NextIssueKey()</c> has already mutated the
    /// tracked entity, and without the rollback that rejected create would consume a key.
    /// </remarks>
    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken ct
    );
}
