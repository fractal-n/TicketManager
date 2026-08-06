using TicketManager.Domain.Issues;

namespace TicketManager.Application.Issues;

/// <summary>Reads and stages issues. Owned by Application, implemented by Infrastructure.</summary>
public interface IIssueRepository
{
    /// <summary>
    /// Finds an issue by its public key, or null.
    /// </summary>
    /// <remarks>
    /// Implementations must return a <b>tracked</b> entity. Every mutation in this unit loads through
    /// here and then relies on <c>SaveChangesAsync</c> noticing the change, so an
    /// <c>AsNoTracking()</c> — correct in <c>UserRepository</c>, which only reads — would make a
    /// transition answer <c>200</c> with the new status in the body and write nothing to Postgres.
    /// No test can catch that: the repository is mocked, so there is no change tracker to get wrong.
    /// </remarks>
    Task<Issue?> GetByKeyAsync(string key, CancellationToken ct);

    /// <summary>Stages a new issue. Nothing is written until the unit of work saves.</summary>
    void Add(Issue issue);
}
