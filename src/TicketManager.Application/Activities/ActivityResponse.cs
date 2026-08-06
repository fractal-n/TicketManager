using TicketManager.Domain.Activities;

namespace TicketManager.Application.Activities;

/// <summary>One entry in an issue's history.</summary>
/// <param name="Id">The entry's own id, not the issue's. Nothing addresses an entry by it.</param>
/// <param name="ActorId">Who did it, read from their token rather than from any request body.</param>
/// <param name="Field">
/// The property that changed — <c>Title</c>, <c>Status</c>, <c>AssigneeId</c> — or <c>Created</c> for
/// the entry recording the issue's creation, which carries neither value.
/// </param>
/// <param name="OldValue">The value before, as a string. Null when the field was empty or on <c>Created</c>.</param>
/// <param name="NewValue">The value after, as a string. Null when the field was cleared.</param>
/// <param name="OccurredAt">Server clock, UTC. This is the field the list is ordered by.</param>
public sealed record ActivityResponse(
    Guid Id,
    Guid ActorId,
    string Field,
    string? OldValue,
    string? NewValue,
    DateTimeOffset OccurredAt
)
{
    public static ActivityResponse From(Activity activity) =>
        new(
            activity.Id,
            activity.ActorId,
            activity.Field,
            activity.OldValue,
            activity.NewValue,
            activity.OccurredAt
        );
}
