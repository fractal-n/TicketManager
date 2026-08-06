using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;

namespace TicketManager.WebApi.Integration.Tests;

// The seeded project and issues, rebuilt in-process. Same project id as DatabaseSeeder writes, so a
// value asserted here means the same thing as one read off the running stack.
internal static class TestIssues
{
    internal static readonly Guid ProjectId = new("0199a000-0000-7000-8000-00000000000a");

    internal static readonly DateTimeOffset CreatedAt = new(2026, 8, 1, 9, 0, 0, TimeSpan.Zero);

    internal static Project Project() =>
        Domain.Projects.Project.Create(ProjectId, "TM", "TicketManager");

    internal static Issue Issue(
        string key = "TM-1",
        IssueType type = IssueType.Task,
        IssueStatus status = IssueStatus.Backlog,
        string title = "Ship the board"
    )
    {
        var issue = Domain.Issues.Issue.Create(
            key,
            ProjectId,
            type,
            title,
            description: null,
            IssuePriority.Medium,
            TestUsers.AdminId,
            parentType: null,
            parentId: null,
            CreatedAt
        );

        // Walked through legal transitions rather than assigned, the same way DatabaseSeeder reaches a
        // status. A back door onto Status would let a test set up a state the workflow cannot produce
        // and then assert a transition out of it that the real system would never face.
        foreach (var step in PathTo(status))
        {
            issue.TransitionTo(step, CreatedAt);
        }

        return issue;
    }

    private static IReadOnlyList<IssueStatus> PathTo(IssueStatus target) =>
        target switch
        {
            IssueStatus.Backlog => [],
            IssueStatus.Todo => [IssueStatus.Todo],
            IssueStatus.InProgress => [IssueStatus.Todo, IssueStatus.InProgress],
            IssueStatus.InReview =>
            [
                IssueStatus.Todo,
                IssueStatus.InProgress,
                IssueStatus.InReview,
            ],
            IssueStatus.Done =>
            [
                IssueStatus.Todo,
                IssueStatus.InProgress,
                IssueStatus.InReview,
                IssueStatus.Done,
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown status."),
        };
}
