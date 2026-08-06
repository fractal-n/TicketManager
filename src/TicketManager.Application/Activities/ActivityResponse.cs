using TicketManager.Domain.Activities;

namespace TicketManager.Application.Activities;

/// <summary>
/// One entry in an issue's history. <c>Field</c> is the property that changed, or
/// <c>Created</c> for the entry recording the issue's creation, which carries neither value.
/// </summary>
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
