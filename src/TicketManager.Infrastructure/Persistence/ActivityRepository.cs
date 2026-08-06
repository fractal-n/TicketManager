using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Activities;
using TicketManager.Domain.Activities;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class ActivityRepository(AppDbContext db) : IActivityRepository
{
    public void Add(Activity activity) => db.Activities.Add(activity);

    public async Task<IReadOnlyList<Activity>> ListForIssueAsync(
        Guid issueId,
        CancellationToken ct
    ) =>
        await db
            .Activities.AsNoTracking()
            .Where(activity => activity.IssueId == issueId)
            .OrderBy(activity => activity.OccurredAt)
            // Unique tiebreaker, and not a formality here: a PATCH that changes three fields writes
            // three entries stamped from one clock read, so they share OccurredAt exactly. Without
            // this the feed could return them in a different order on every read, and no mocked
            // repository would ever show it.
            .ThenBy(activity => activity.Id)
            .ToListAsync(ct);
}
