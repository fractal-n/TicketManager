using TicketManager.Domain.Activities;

namespace TicketManager.Application.Activities;

/// <summary>
/// Appends to and reads an issue's history. Owned by Application, implemented by Infrastructure.
/// There is no update and no delete, because <c>Activity</c> has none.
/// </summary>
public interface IActivityRepository
{
    /// <summary>Stages a history entry. Nothing is written until the unit of work saves.</summary>
    void Add(Activity activity);

    /// <summary>One issue's history, oldest first.</summary>
    Task<IReadOnlyList<Activity>> ListForIssueAsync(Guid issueId, CancellationToken ct);
}
