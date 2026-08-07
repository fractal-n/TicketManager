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
            // Unique tiebreaker: a PATCH changing three fields writes three entries from one clock
            // read, sharing OccurredAt exactly - a mocked repository would never show the reorder.
            .ThenBy(activity => activity.Id)
            .ToListAsync(ct);
}
