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

    // IssueConfiguration and request validation both read these constants rather than repeating
    // the numbers - see docs/coding-standards.md § Bad input gets a 400, not a 500.
    public const int KeyMaxLength = 20;
    public const int TitleMaxLength = 256;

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
        // No emptiness check on title: request validation owns that and returns 400.
        // parentType is passed in, not looked up - the hierarchy rule is domain logic, but
        // loading the parent is I/O, which the caller owns.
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

    /// <summary>
    /// Applies an edit to the fields a <c>PATCH</c> may change. Every argument is the value the field
    /// should end up with, so a caller merging a partial request resolves absent-versus-cleared
    /// before calling: there is no notion here of a field that was not sent.
    /// </summary>
    public void UpdateDetails(
        string title,
        string? description,
        IssuePriority priority,
        int? storyPoints,
        DateTimeOffset now
    )
    {
        // No emptiness/length check, and no diff against current values - both belong to the
        // caller, for the reason Create gives. The service needs the per-field diff anyway, to
        // write one Activity row per changed field.
        Title = title.Trim();
        Description = description;
        Priority = priority;
        StoryPoints = storyPoints;
        UpdatedAt = now;
    }
}

// No IssueRank type: board and backlog order by CreatedAt with Id as tiebreaker.
// See architecture.md § Ordering.
