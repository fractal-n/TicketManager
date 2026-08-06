namespace TicketManager.Domain.Issues;

public enum IssueType
{
    Epic,
    Story,
    Task,
    Bug,
}

public enum IssueStatus
{
    Backlog,
    Todo,
    InProgress,
    InReview,
    Done,
}

public enum IssuePriority
{
    Low,
    Medium,
    High,
    Critical,
}

/// <summary>A unit of work on a project, addressed publicly by its key (<c>TM-14</c>).</summary>
public sealed class Issue
{
    private Issue() { } // EF materialisation

    public Guid Id { get; private set; }
    public string Key { get; private set; } = null!;
    public Guid ProjectId { get; private set; }
    public IssueType Type { get; private set; }
    public string Title { get; private set; } = null!;
    public string? Description { get; private set; }
    public IssueStatus Status { get; private set; }
    public IssuePriority Priority { get; private set; }
    public int? StoryPoints { get; private set; }
    public Guid? AssigneeId { get; private set; }
    public Guid ReporterId { get; private set; }
    public Guid? ParentId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Issue Create(
        string key,
        Guid projectId,
        IssueType type,
        string title,
        string? description,
        IssuePriority priority,
        Guid reporterId,
        IssueType? parentType,
        Guid? parentId,
        DateTimeOffset now
    )
    {
        // No emptiness check on title. Request validation owns that and returns 400; repeating it
        // here would give the same input two different status codes depending on which layer
        // happened to catch it first.
        //
        // parentType is passed in rather than looked up: the hierarchy rule belongs to the domain,
        // but loading the parent is I/O. The caller resolves it, we judge it.
        IssueHierarchy.EnsureValidParent(type, parentType);

        return new Issue
        {
            Id = Guid.CreateVersion7(),
            Key = key,
            ProjectId = projectId,
            Type = type,
            Title = title.Trim(),
            Description = description,
            Status = IssueStatus.Backlog,
            Priority = priority,
            ReporterId = reporterId,
            ParentId = parentId,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>Applies a status transition, or throws if the workflow forbids it.</summary>
    public void TransitionTo(IssueStatus target, DateTimeOffset now)
    {
        IssueWorkflow.EnsureAllowed(Status, target);
        Status = target;
        UpdatedAt = now;
    }

    public void AssignTo(Guid? assigneeId, DateTimeOffset now)
    {
        AssigneeId = assigneeId;
        UpdatedAt = now;
    }
}

// No IssueRank type, and no Rank property above. Board columns and the backlog order by CreatedAt
// with Id as tiebreaker - see architecture.md, Ordering, for why manual within-column ordering is
// deliberately absent from a Kanban board.
