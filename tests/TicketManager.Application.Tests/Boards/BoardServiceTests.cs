using Microsoft.Extensions.Logging.Abstractions;
using TicketManager.Application.Boards;
using TicketManager.Application.Issues;
using TicketManager.Application.Projects;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;

namespace TicketManager.Application.Tests.Boards;

// The board's two halves split cleanly across the two things that can prove them. Column shape -
// which columns exist, in what order, and which issue lands where - is decided here and asserted
// below. The order of the rows *inside* a column is Postgres's, and no mocked repository can show
// it, so scripts/verify.ps1 owns that half. -> docs/testing-guide.md.
public class BoardServiceTests
{
    private static readonly Guid ProjectId = new("0199a000-0000-7000-8000-00000000000a");
    private static readonly Guid ReporterId = new("0199a000-0000-7000-8000-000000000001");
    private static readonly DateTimeOffset Now = new(2026, 8, 6, 9, 0, 0, TimeSpan.Zero);

    private readonly Mock<IIssueRepository> _issues = new();
    private readonly Mock<IProjectRepository> _projects = new();

    [Fact]
    public async Task GetAsync_WhenTheProjectIsUnknown_ThrowsNotFoundNamingIt()
    {
        // An unconfigured Moq already returns null; passed explicitly so the absence reads as the
        // scenario rather than an unfinished arrangement.
        _projects
            .Setup(repository => repository.GetByKeyAsync("ZZ", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Project?)null);

        var exception = await Should.ThrowAsync<NotFoundException>(() =>
            Service().GetAsync("ZZ", CancellationToken.None)
        );

        exception.Message.ShouldContain("ZZ");
    }

    [Fact]
    public async Task GetAsync_WithNoIssuesAtAll_StillReturnsEveryColumnInWorkflowOrder()
    {
        GivenProject();

        // Arranged even though it is empty: an unconfigured Moq returns null for a list-returning
        // method, not an empty list, and the service is right not to defend against a repository
        // that cannot exist. -> docs/testing-guide.md.
        GivenIssues();

        var board = await Service().GetAsync("TM", CancellationToken.None);

        // Workflow order, not alphabetical and not the order rows happened to come back in: the
        // columns are built from the enum, so a status nobody is working in cannot go missing and
        // leave the UI rendering four columns.
        board
            .Columns.Select(column => column.Status)
            .ShouldBe([
                IssueStatus.Backlog,
                IssueStatus.Todo,
                IssueStatus.InProgress,
                IssueStatus.InReview,
                IssueStatus.Done,
            ]);

        board.Columns.ShouldAllBe(column => column.Items.Count == 0);
    }

    [Fact]
    public async Task GetAsync_WithIssuesInSomeStatuses_PutsEachInItsOwnColumn()
    {
        GivenProject();
        GivenIssues(
            NewIssue("TM-1"),
            NewIssue("TM-2", IssueStatus.Todo),
            NewIssue("TM-3", IssueStatus.Todo, IssueStatus.InProgress)
        );

        var board = await Service().GetAsync("TM", CancellationToken.None);

        Column(board, IssueStatus.Backlog).Items.Single().Key.ShouldBe("TM-1");
        Column(board, IssueStatus.Todo).Items.Single().Key.ShouldBe("TM-2");
        Column(board, IssueStatus.InProgress).Items.Single().Key.ShouldBe("TM-3");
    }

    [Fact]
    public async Task GetAsync_WithNothingInAStatus_LeavesThatColumnEmptyRatherThanAbsent()
    {
        GivenProject();
        GivenIssues(NewIssue("TM-1"));

        var board = await Service().GetAsync("TM", CancellationToken.None);

        Column(board, IssueStatus.Done).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetAsync_WithSeveralIssuesInOneColumn_KeepsTheRepositorysOrder()
    {
        GivenProject();
        GivenIssues(NewIssue("TM-7"), NewIssue("TM-8"), NewIssue("TM-9"));

        var board = await Service().GetAsync("TM", CancellationToken.None);

        // The repository orders by CreatedAt then Id and the service must not reshuffle. This proves
        // only that the order survives the grouping - that Postgres produced the right order in the
        // first place is verify.ps1's to prove.
        Column(board, IssueStatus.Backlog)
            .Items.Select(item => item.Key)
            .ShouldBe(["TM-7", "TM-8", "TM-9"]);
    }

    [Fact]
    public async Task GetAsync_WithALowerCaseProjectKey_AnswersWithTheStoredKey()
    {
        // The repository normalises the key, the same way it does for an issue key, so the service
        // hands "tm" through untouched and reports back what the project row actually says.
        _projects
            .Setup(repository => repository.GetByKeyAsync("tm", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Project.Create(ProjectId, "TM", "TicketManager"));

        GivenIssues();

        var board = await Service().GetAsync("tm", CancellationToken.None);

        board.ProjectKey.ShouldBe("TM");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetAsync_WithABlankProjectKey_ThrowsValidation(string projectKey) =>
        await Should.ThrowAsync<ValidationException>(() =>
            Service().GetAsync(projectKey, CancellationToken.None)
        );

    [Fact]
    public async Task GetAsync_WithAProjectKeyOverTheColumnWidth_ThrowsValidation()
    {
        var projectKey = new string('x', Project.KeyMaxLength + 1);

        // It would match no row and 404 regardless. The bound is what stops that 404's detail
        // reflecting an arbitrary route segment back at the caller.
        await Should.ThrowAsync<ValidationException>(() =>
            Service().GetAsync(projectKey, CancellationToken.None)
        );
    }

    // ----------------------------------------------------------------- setup

    private BoardService Service() =>
        new(_issues.Object, _projects.Object, NullLogger<BoardService>.Instance);

    private void GivenProject() =>
        _projects
            .Setup(repository => repository.GetByKeyAsync("TM", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Project.Create(ProjectId, "TM", "TicketManager"));

    private void GivenIssues(params Issue[] issues) =>
        _issues
            .Setup(repository =>
                repository.ListForBoardAsync(ProjectId, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(issues);

    private static BoardColumn Column(BoardResponse board, IssueStatus status) =>
        board.Columns.Single(column => column.Status == status);

    // Statuses are reached by walking the transitions named at the call site rather than by assigning
    // Status, the same way DatabaseSeeder reaches one. A back door onto Status would let a test set up
    // a state the workflow cannot produce.
    private static Issue NewIssue(string key, params IssueStatus[] transitions)
    {
        var issue = Issue.Create(
            key,
            ProjectId,
            IssueType.Task,
            "Ship it",
            description: null,
            IssuePriority.Medium,
            ReporterId,
            parentType: null,
            parentId: null,
            Now
        );

        foreach (var target in transitions)
        {
            issue.TransitionTo(target, Now);
        }

        return issue;
    }
}
