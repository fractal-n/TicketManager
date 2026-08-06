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

    /// <summary>
    /// One page of issues matching <paramref name="filter"/>, with the total the filter matched
    /// before paging.
    /// </summary>
    /// <remarks>
    /// The filter arrives fully resolved, so implementations apply it and never default anything.
    /// <b>Every ordering must end in a unique tiebreaker</b> — a sort over a non-unique key silently
    /// repeats and drops rows across pages, and a mocked repository returning a <c>List&lt;&gt;</c>
    /// cannot show it. Only <c>scripts/verify.ps1</c> can.
    /// </remarks>
    Task<(IReadOnlyList<Issue> Items, int TotalCount)> SearchAsync(
        IssueFilter filter,
        CancellationToken ct
    );

    /// <summary>
    /// Every issue in a project, ordered by <c>CreatedAt</c> then <c>Id</c> — the order the board's
    /// columns are built from. Unpaged: the caller groups the rows into columns.
    /// </summary>
    Task<IReadOnlyList<Issue>> ListForBoardAsync(Guid projectId, CancellationToken ct);

    /// <summary>Stages a new issue. Nothing is written until the unit of work saves.</summary>
    void Add(Issue issue);
}
