using TicketManager.Domain.Issues;

namespace TicketManager.Domain.Tests.Issues;

public class IssueTests
{
    private static readonly Guid ProjectId = Guid.CreateVersion7();
    private static readonly Guid ReporterId = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = new(2026, 8, 5, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_Always_StartsInBacklog()
    {
        var issue = NewIssue();

        issue.Status.ShouldBe(IssueStatus.Backlog);
    }

    [Fact]
    public void Create_Always_TrimsTheTitle()
    {
        var issue = NewIssue(title: "  Ship the board  ");

        issue.Title.ShouldBe("Ship the board");
    }

    [Fact]
    public void Create_WithAParentTheHierarchyForbids_Throws()
    {
        // Through Create rather than IssueHierarchy directly: this is what proves Create consults
        // the rule at all, which no test of the rule in isolation can show.
        Should.Throw<DomainException>(() =>
            NewIssue(type: IssueType.Epic, parentType: IssueType.Story)
        );
    }

    [Fact]
    public void TransitionTo_ForALegalTarget_MovesStatusAndStampsUpdatedAt()
    {
        var issue = NewIssue();
        var later = Now.AddHours(2);

        issue.TransitionTo(IssueStatus.Todo, later);

        issue.Status.ShouldBe(IssueStatus.Todo);
        issue.UpdatedAt.ShouldBe(later);
    }

    [Fact]
    public void TransitionTo_ForAnIllegalTarget_LeavesTheIssueUntouched()
    {
        var issue = NewIssue();

        Should.Throw<DomainException>(() => issue.TransitionTo(IssueStatus.Done, Now.AddHours(2)));

        issue.Status.ShouldBe(IssueStatus.Backlog);
        issue.UpdatedAt.ShouldBe(Now);
    }

    [Fact]
    public void AssignTo_WithAUser_SetsTheAssigneeAndStampsUpdatedAt()
    {
        var issue = NewIssue();
        var assignee = Guid.CreateVersion7();
        var later = Now.AddHours(2);

        issue.AssignTo(assignee, later);

        issue.AssigneeId.ShouldBe(assignee);
        issue.UpdatedAt.ShouldBe(later);
    }

    [Fact]
    public void AssignTo_WithNull_ClearsTheAssignee()
    {
        var issue = NewIssue();
        issue.AssignTo(Guid.CreateVersion7(), Now);

        issue.AssignTo(null, Now.AddHours(2));

        issue.AssigneeId.ShouldBeNull();
    }

    private static Issue NewIssue(
        IssueType type = IssueType.Task,
        string title = "Ship the board",
        IssueType? parentType = null
    ) =>
        Issue.Create(
            "TM-1",
            ProjectId,
            type,
            title,
            description: null,
            IssuePriority.Medium,
            ReporterId,
            parentType,
            parentType is null ? null : Guid.CreateVersion7(),
            Now
        );
}
