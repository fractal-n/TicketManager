using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class IssueRepository(AppDbContext db) : IIssueRepository
{
    public async Task<Issue?> GetByKeyAsync(string key, CancellationToken ct)
    {
        // ToUpper() in a Where fails EF translation (docs/ops-runbook.md); keys are upper-cased.
        var normalised = key.Trim().ToUpperInvariant();

        // No AsNoTracking: this mutation path relies on SaveChangesAsync noticing the domain's
        // change. AsNoTracking would answer 200 with the new status while leaving Postgres
        // untouched - no test can catch that (repository is mocked); only verify.ps1's re-read.
        return await db.Issues.FirstOrDefaultAsync(issue => issue.Key == normalised, ct);
    }

    public async Task<(IReadOnlyList<Issue> Items, int TotalCount)> SearchAsync(
        IssueFilter filter,
        CancellationToken ct
    )
    {
        IQueryable<Issue> matching = db.Issues.AsNoTracking();

        if (filter.Text is { } text)
        {
            // ILike, not Contains: EF can't translate Contains+StringComparison (throws at runtime).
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

        // Checked before id: boundary maps assigneeId=unassigned to this flag with a null id.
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
            // Two levels deep (Epic -> Story -> Task|Bug), else stories match but the tasks/bugs
            // beneath them don't. EF turns the inner Any into an EXISTS subquery - verify.ps1
            // checks a grandchild returns, since a mocked repo can't catch this.
            matching = matching.Where(issue =>
                issue.ParentId == epicId
                || db.Issues.Any(parent => parent.Id == issue.ParentId && parent.ParentId == epicId)
            );
        }

        // Counted before ordering (wasted work otherwise). Count and page are 2 round trips, not
        // one transaction, so totalCount can drift under a concurrent create - accepted.
        var totalCount = await matching.CountAsync(ct);

        // long: for a large page, int multiplication silently overflows to a negative Skip.
        var skip = (long)(filter.Page - 1) * filter.PageSize;

        // Returns early: negative OFFSET errors in Postgres, and a page past the end is empty anyway.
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
            // Unique tiebreaker: see Order() below - same total-order requirement applies here.
            .ThenBy(issue => issue.Id)
            .ToListAsync(ct);

    public void Add(Issue issue) => db.Issues.Add(issue);

    // Every branch ends in a unique Id tiebreaker: paging needs a *total* order, or two rows
    // sharing a sort value can land on both pages or neither. A mocked repository returning a
    // List<> reproduces none of this.
    private static IOrderedQueryable<Issue> Order(IQueryable<Issue> issues, IssueSort sort) =>
        sort switch
        {
            IssueSort.Newest => issues
                .OrderByDescending(issue => issue.CreatedAt)
                .ThenBy(issue => issue.Id),
            IssueSort.Oldest => issues.OrderBy(issue => issue.CreatedAt).ThenBy(issue => issue.Id),
            // HasConversion<string>() (IssueConfiguration) makes OrderBy(Priority) sort alphabetically
            // (Critical, High, Low, Medium) - the rank below is a CASE expression that fixes it.
            // -> docs/coding-standards.md § A string converter. No throw here (EF can't translate one
            // in an expression tree), so a new IssuePriority silently ranks with Low unless updated.
            IssueSort.Priority => issues
                .OrderBy(issue =>
                    issue.Priority == IssuePriority.Critical ? 0
                    : issue.Priority == IssuePriority.High ? 1
                    : issue.Priority == IssuePriority.Medium ? 2
                    : 3
                )
                .ThenByDescending(issue => issue.CreatedAt)
                .ThenBy(issue => issue.Id),
            // Not defensive: boundary rejects bad sorts already; a new one should fail loudly here.
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort."),
        };

    // Escapes LIKE wildcards % and _ for literal matches; not security (EF parameterises anyway).
    // Backslash first, or the escapes added after it get escaped in turn.
    private static string EscapeLikePattern(string text) =>
        text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
