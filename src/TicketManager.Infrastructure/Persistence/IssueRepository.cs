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

    public void Add(Issue issue) => db.Issues.Add(issue);
}
