namespace TicketManager.Domain.Activities;

/// <summary>
/// One append-only entry in an issue's history. There is no update and no delete: the audit trail is
/// only worth having if it cannot be rewritten.
/// </summary>
public sealed class Activity
{
    private Activity() { } // EF materialisation

    /// <summary>The <see cref="Field"/> value on the entry that records an issue's creation.</summary>
    public const string CreatedField = "Created";

    public Guid Id { get; private set; }
    public Guid IssueId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Field { get; private set; } = null!;
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    public static Activity Created(Guid issueId, Guid actorId, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            IssueId = issueId,
            ActorId = actorId,
            Field = CreatedField,
            OccurredAt = now,
        };

    public static Activity FieldChanged(
        Guid issueId,
        Guid actorId,
        string field,
        string? oldValue,
        string? newValue,
        DateTimeOffset now
    ) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            IssueId = issueId,
            ActorId = actorId,
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            OccurredAt = now,
        };
}
