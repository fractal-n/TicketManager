using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class IssueRepository(AppDbContext db) : IIssueRepository
{
    public async Task<Issue?> GetByKeyAsync(string key, CancellationToken ct)
    {
        // Normalised in C#, never in the predicate - the same rule UserRepository follows, and for the
        // same two reasons: a ToUpper() inside a Where is the EF translation failure
        // docs/ops-runbook.md names, and it would discard the unique index on key. Keys are stored
        // upper-cased because Project.Create upper-cases the project key that forms them, so a caller
        // sending tm-1 is asking for a row that exists.
        var normalised = key.Trim().ToUpperInvariant();

        // No AsNoTracking, deliberately, and unlike every read in UserRepository. Each mutation in
        // this unit loads through here and then relies on SaveChangesAsync noticing what the domain
        // changed; AsNoTracking would make a transition answer 200 with the new status in its body and
        // leave Postgres untouched. Nothing in the test suite can catch that - the repository is
        // mocked, so there is no change tracker to get wrong - which is why it is written down here
        // and probed by a re-read in scripts/verify.ps1.
        return await db.Issues.FirstOrDefaultAsync(issue => issue.Key == normalised, ct);
    }

    public async Task<(IReadOnlyList<Issue> Items, int TotalCount)> SearchAsync(
        IssueFilter filter,
        CancellationToken ct
    )
    {
        // AsNoTracking, unlike GetByKeyAsync above: nothing on this path mutates what it read, and a
        // page of up to a hundred issues would otherwise sit in the change tracker for nothing.
        IQueryable<Issue> matching = db.Issues.AsNoTracking();

        if (filter.Text is { } text)
        {
            // ILike, not Contains. Postgres LIKE is case-sensitive, so Contains would answer nothing
            // for a lower-cased needle, and EF cannot translate a Contains carrying a
            // StringComparison at all - that throws at runtime, where no test here would meet it.
            var pattern = $"%{EscapeLikePattern(text)}%";

            matching = matching.Where(issue =>
                EF.Functions.ILike(issue.Title, pattern) || EF.Functions.ILike(issue.Key, pattern)
            );
        }

        if (filter.Type is { } type)
        {
            matching = matching.Where(issue => issue.Type == type);
        }

        if (filter.Status is { } status)
        {
            matching = matching.Where(issue => issue.Status == status);
        }

        if (filter.Priority is { } priority)
        {
            matching = matching.Where(issue => issue.Priority == priority);
        }

        // Checked before the id, because the two are exclusive by construction: the boundary turns
        // assigneeId=unassigned into this flag and a null id, so an id can only be here when the flag
        // is not set.
        if (filter.UnassignedOnly)
        {
            matching = matching.Where(issue => issue.AssigneeId == null);
        }
        else if (filter.AssigneeId is { } assigneeId)
        {
            matching = matching.Where(issue => issue.AssigneeId == assigneeId);
        }

        if (filter.EpicId is { } epicId)
        {
            // Two levels deep, because the hierarchy is Epic -> Story -> (Task | Bug): matching only
            // the epic's direct children would return its stories and drop every task and bug beneath
            // them, which on a board of mostly tasks reads as a broken filter.
            //
            // EF turns the inner Any into an EXISTS subquery. This is the one clause in this method
            // whose translation is not obvious, which is why scripts/verify.ps1 asserts that a
            // grandchild comes back rather than settling for a 200.
            matching = matching.Where(issue =>
                issue.ParentId == epicId
                || db.Issues.Any(parent => parent.Id == issue.ParentId && parent.ParentId == epicId)
            );
        }

        // Counted before the ordering is applied - an ORDER BY inside a COUNT is work Postgres does and
        // then discards. This and the page below are two round trips rather than one transaction, so a
        // create landing between them can leave totalCount one ahead of what the page holds. Accepted:
        // the alternative is a transaction around every list request to make a pager's number exact.
        var totalCount = await matching.CountAsync(ct);

        // long, because for a large page the int multiplication silently overflows to a NEGATIVE Skip.
        var skip = (long)(filter.Page - 1) * filter.PageSize;

        // A page past the end is a legitimate request with nothing to fetch, so it costs no second
        // round trip - and returning here is also what keeps the cast below in range, since a negative
        // OFFSET reaches Postgres as an error and answers 500 for a request that has a correct answer.
        if (skip >= totalCount)
        {
            return ([], totalCount);
        }

        var items = await Order(matching, filter.Sort)
            .Skip((int)skip)
            .Take(filter.PageSize)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<Issue>> ListForBoardAsync(
        Guid projectId,
        CancellationToken ct
    ) =>
        await db
            .Issues.AsNoTracking()
            .Where(issue => issue.ProjectId == projectId)
            .OrderBy(issue => issue.CreatedAt)
            // Unique tiebreaker, and not a formality: the concurrent-create burst in
            // scripts/verify.ps1 puts several rows in the same instant, and the caller groups this
            // list into columns without re-sorting, so a non-total order here is a board whose
            // columns shuffle between reads.
            .ThenBy(issue => issue.Id)
            .ToListAsync(ct);

    public void Add(Issue issue) => db.Issues.Add(issue);

    // Every branch ends in a unique tiebreaker, ascending by Id even under a descending primary sort:
    // what paging needs is a *total* order, not a matching direction. Without it two rows sharing a
    // sort value can appear on both page 1 and page 2, or on neither, and Postgres promises nothing
    // about which. A mocked repository returning a List<> reproduces none of this.
    private static IOrderedQueryable<Issue> Order(IQueryable<Issue> issues, IssueSort sort) =>
        sort switch
        {
            IssueSort.Newest => issues
                .OrderByDescending(issue => issue.CreatedAt)
                .ThenBy(issue => issue.Id),
            IssueSort.Oldest => issues.OrderBy(issue => issue.CreatedAt).ThenBy(issue => issue.Id),
            // Priority is stored as the enum NAME, because IssueConfiguration maps it with
            // HasConversion<string>() - so EF applies that converter to the ordering too and
            // OrderBy(issue => issue.Priority) becomes ORDER BY on a varchar, sorting
            // ALPHABETICALLY: Critical, High, Low, Medium. The rank below translates to a CASE and is
            // the only ordering that matches the enum.
            //
            // Nothing warns about the wrong version, and alphabetical also happens to put Critical
            // first - so the obvious check passes against it and only the Medium-before-Low pair can
            // tell the two apart. -> docs/coding-standards.md, § A string converter.
            //
            // The final arm is Low, and unlike the switch's default below it cannot throw for an
            // unhandled member: this lambda becomes a CASE expression in SQL, and EF translates no
            // throw. So a fifth IssuePriority would silently rank alongside Low, and this is the one
            // place that has to change if Domain ever adds one.
            IssueSort.Priority => issues
                .OrderBy(issue =>
                    issue.Priority == IssuePriority.Critical ? 0
                    : issue.Priority == IssuePriority.High ? 1
                    : issue.Priority == IssuePriority.Medium ? 2
                    : 3
                )
                .ThenByDescending(issue => issue.CreatedAt)
                .ThenBy(issue => issue.Id),
            // Not defensive: the boundary has already rejected an undefined member. This is what makes
            // a *new* IssueSort member fail loudly here rather than silently getting Newest's order,
            // the same reason DatabaseSeeder.PathTo throws on one.
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort."),
        };

    // % and _ are LIKE wildcards and \ escapes them, so a caller searching for "100%" or "snake_case"
    // would otherwise get a pattern matching far more than they typed. Not a security measure - EF
    // binds the pattern as a parameter either way - which is why it is about matching, not injection.
    // Backslash is replaced first, or the escapes added after it would themselves be escaped.
    private static string EscapeLikePattern(string text) =>
        text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
