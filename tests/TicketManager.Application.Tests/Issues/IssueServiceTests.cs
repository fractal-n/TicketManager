using Microsoft.Extensions.Logging.Abstractions;
using TicketManager.Application;
using TicketManager.Application.Activities;
using TicketManager.Application.Common;
using TicketManager.Application.Issues;
using TicketManager.Application.Projects;
using TicketManager.Application.Users;
using TicketManager.Domain;
using TicketManager.Domain.Activities;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;

namespace TicketManager.Application.Tests.Issues;

public class IssueServiceTests
{
    private static readonly Guid ActorId = new("0199a000-0000-7000-8000-000000000001");
    private static readonly Guid AssigneeId = new("0199a000-0000-7000-8000-000000000002");
    private static readonly Guid ProjectId = new("0199a000-0000-7000-8000-00000000000a");
    private static readonly DateTimeOffset Now = new(2026, 8, 6, 9, 0, 0, TimeSpan.Zero);

    private readonly Mock<IIssueRepository> _issues = new();
    private readonly Mock<IProjectRepository> _projects = new();
    private readonly Mock<IActivityRepository> _activities = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly List<Activity> _written = [];

    public IssueServiceTests()
    {
        // Captured rather than asserted through Verify on every call. What the tests below care about
        // is which history entries a mutation produced, and reading them out of a list says that
        // directly - Verify with an It.Is predicate says it by elimination.
        _activities
            .Setup(repository => repository.Add(It.IsAny<Activity>()))
            .Callback<Activity>(_written.Add);

        // The real implementation opens a transaction, runs the work, and commits. Here it just runs
        // the work, so the service's own logic is exercised while the transaction mechanics - which
        // belong to EF and are proven by scripts/verify.ps1 - are not simulated.
        _unitOfWork
            .Setup(unitOfWork =>
                unitOfWork.ExecuteInTransactionAsync(
                    It.IsAny<Func<CancellationToken, Task<IssueResponse>>>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(
                (Func<CancellationToken, Task<IssueResponse>> work, CancellationToken ct) =>
                    work(ct)
            );
    }

    // ---------------------------------------------------------------- create

    [Fact]
    public async Task CreateAsync_WithAValidRequest_TakesTheKeyFromTheProjectSequence()
    {
        var project = NewProject();
        GivenProject(project);

        var response = await Service().CreateAsync(NewRequest(), ActorId, CancellationToken.None);

        // A fresh project sits at sequence 0, so the first key is TM-1 and the sequence has moved.
        response.Key.ShouldBe("TM-1");
        project.IssueSequence.ShouldBe(1);
    }

    [Fact]
    public async Task CreateAsync_WithAValidRequest_ReportsTheCallerAsReporter()
    {
        GivenProject(NewProject());

        var response = await Service().CreateAsync(NewRequest(), ActorId, CancellationToken.None);

        // The actor is a parameter, not a request field. This is the assertion that keeps the audit
        // trail non-forgeable at this layer; the endpoint tier proves the body cannot override it.
        response.ReporterId.ShouldBe(ActorId);
    }

    [Fact]
    public async Task CreateAsync_WithAValidRequest_WritesACreatedActivity()
    {
        GivenProject(NewProject());

        await Service().CreateAsync(NewRequest(), ActorId, CancellationToken.None);

        var activity = _written.ShouldHaveSingleItem();
        activity.Field.ShouldBe(Activity.CreatedField);
        activity.ActorId.ShouldBe(ActorId);
    }

    [Fact]
    public async Task CreateAsync_WithNoPriority_DefaultsToMediumRatherThanTheEnumsZeroValue()
    {
        GivenProject(NewProject());

        var response = await Service()
            .CreateAsync(NewRequest(priority: null), ActorId, CancellationToken.None);

        // Low is IssuePriority's ordinal zero, so this is the assertion that an omitted priority was
        // decided rather than defaulted by System.Text.Json.
        response.Priority.ShouldBe(IssuePriority.Medium);
    }

    [Fact]
    public async Task CreateAsync_WhenTheProjectIsUnknown_ThrowsNotFound()
    {
        _projects
            .Setup(repository =>
                repository.GetByKeyForUpdateAsync("XX", It.IsAny<CancellationToken>())
            )
            .ReturnsAsync((Project?)null);

        var exception = await Should.ThrowAsync<NotFoundException>(() =>
            Service().CreateAsync(NewRequest(projectKey: "XX"), ActorId, CancellationToken.None)
        );

        exception.Message.ShouldContain("XX");
    }

    [Fact]
    public async Task CreateAsync_WhenTheParentKeyIsUnknown_ThrowsNotFound()
    {
        GivenProject(NewProject());
        GivenIssue("TM-9", null);

        var exception = await Should.ThrowAsync<NotFoundException>(() =>
            Service().CreateAsync(NewRequest(parentKey: "TM-9"), ActorId, CancellationToken.None)
        );

        exception.Message.ShouldContain("TM-9");
    }

    [Fact]
    public async Task CreateAsync_WithAParentTheHierarchyForbids_ThrowsDomainExceptionAndSavesNothing()
    {
        GivenProject(NewProject());
        GivenIssue("TM-3", NewIssue(type: IssueType.Task));

        // A Story under a Task is not a legal parenting. The domain judges it, so this is a 409 rather
        // than a 400 - and the point of the second assertion is that the rejected create never
        // reached a save, which is what stops the NextIssueKey increment from committing and burning
        // a key.
        await Should.ThrowAsync<DomainException>(() =>
            Service()
                .CreateAsync(
                    NewRequest(type: IssueType.Story, parentKey: "TM-3"),
                    ActorId,
                    CancellationToken.None
                )
        );

        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateAsync_WithNoTitle_ThrowsValidation(string? title)
    {
        GivenProject(NewProject());

        await Should.ThrowAsync<ValidationException>(() =>
            Service().CreateAsync(NewRequest(title: title), ActorId, CancellationToken.None)
        );
    }

    [Fact]
    public async Task CreateAsync_WithATitleOverTheColumnWidth_ThrowsValidation()
    {
        GivenProject(NewProject());
        var title = new string('x', Issue.TitleMaxLength + 1);

        // Rejected here rather than by Postgres, which would raise 22001 and surface as a 500 for what
        // is plainly a bad request.
        await Should.ThrowAsync<ValidationException>(() =>
            Service().CreateAsync(NewRequest(title: title), ActorId, CancellationToken.None)
        );
    }

    [Fact]
    public async Task CreateAsync_WithNoType_ThrowsValidationRatherThanDefaultingToEpic()
    {
        GivenProject(NewProject());

        // IssueType's ordinal zero is Epic, so an omitted type binds to a real-looking value. Without
        // this check a body with no type would silently raise an Epic.
        await Should.ThrowAsync<ValidationException>(() =>
            Service().CreateAsync(NewRequest(type: null), ActorId, CancellationToken.None)
        );
    }

    [Fact]
    public async Task CreateAsync_WithATypeOutsideTheEnum_ThrowsValidation()
    {
        GivenProject(NewProject());

        // JsonStringEnumConverter still accepts numbers, so (IssueType)99 arrives without complaint
        // and would reach a HasConversion<string>() column as the literal "99".
        await Should.ThrowAsync<ValidationException>(() =>
            Service().CreateAsync(NewRequest(type: (IssueType)99), ActorId, CancellationToken.None)
        );
    }

    // ------------------------------------------------------------------- get

    [Fact]
    public async Task GetAsync_WhenTheKeyIsUnknown_ThrowsNotFoundNamingIt()
    {
        GivenIssue("TM-404", null);

        var exception = await Should.ThrowAsync<NotFoundException>(() =>
            Service().GetAsync("TM-404", CancellationToken.None)
        );

        exception.Message.ShouldContain("TM-404");
    }

    // ------------------------------------------------------------ transition

    [Fact]
    public async Task TransitionAsync_ForALegalTarget_MovesTheStatusAndWritesOneActivity()
    {
        var issue = NewIssue();
        GivenIssue("TM-1", issue);

        var response = await Service()
            .TransitionAsync("TM-1", new TransitionRequest(IssueStatus.Todo), ActorId, default);

        response.Status.ShouldBe(IssueStatus.Todo);

        var activity = _written.ShouldHaveSingleItem();
        activity.Field.ShouldBe(nameof(Issue.Status));
        activity.OldValue.ShouldBe(nameof(IssueStatus.Backlog));
        activity.NewValue.ShouldBe(nameof(IssueStatus.Todo));
    }

    [Fact]
    public async Task TransitionAsync_ForAnIllegalTarget_ThrowsAndSavesNothing()
    {
        GivenIssue("TM-1", NewIssue());

        var exception = await Should.ThrowAsync<DomainException>(() =>
            Service()
                .TransitionAsync("TM-1", new TransitionRequest(IssueStatus.Done), ActorId, default)
        );

        // Both state names, not the whole sentence: the message must stay diagnostic while its exact
        // wording is allowed to change.
        exception.Message.ShouldContain(nameof(IssueStatus.Backlog));
        exception.Message.ShouldContain(nameof(IssueStatus.Done));

        _written.ShouldBeEmpty();
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task TransitionAsync_WithNoTargetStatus_ThrowsValidation()
    {
        GivenIssue("TM-1", NewIssue());

        await Should.ThrowAsync<ValidationException>(() =>
            Service().TransitionAsync("TM-1", new TransitionRequest(null), ActorId, default)
        );
    }

    // ---------------------------------------------------------------- assign

    [Fact]
    public async Task AssignAsync_WithAKnownUser_SetsTheAssigneeAndWritesOneActivity()
    {
        GivenIssue("TM-1", NewIssue());
        GivenUserExists(AssigneeId);

        var response = await Service()
            .AssignAsync("TM-1", new AssignRequest(AssigneeId), ActorId, default);

        response.AssigneeId.ShouldBe(AssigneeId);

        var activity = _written.ShouldHaveSingleItem();
        activity.Field.ShouldBe(nameof(Issue.AssigneeId));
        activity.OldValue.ShouldBeNull();
        activity.NewValue.ShouldBe(AssigneeId.ToString());
    }

    [Fact]
    public async Task AssignAsync_WithNull_UnassignsAndRecordsThePreviousAssignee()
    {
        var issue = NewIssue();
        issue.AssignTo(AssigneeId, Now);
        GivenIssue("TM-1", issue);

        var response = await Service()
            .AssignAsync("TM-1", new AssignRequest(null), ActorId, default);

        response.AssigneeId.ShouldBeNull();

        var activity = _written.ShouldHaveSingleItem();
        activity.OldValue.ShouldBe(AssigneeId.ToString());
        activity.NewValue.ShouldBeNull();
    }

    [Fact]
    public async Task AssignAsync_WithAnUnknownUser_ThrowsNotFoundRatherThanLettingTheForeignKeyFail()
    {
        GivenIssue("TM-1", NewIssue());
        _users
            .Setup(repository => repository.ExistsAsync(AssigneeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var exception = await Should.ThrowAsync<NotFoundException>(() =>
            Service().AssignAsync("TM-1", new AssignRequest(AssigneeId), ActorId, default)
        );

        exception.Message.ShouldContain(AssigneeId.ToString());
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task AssignAsync_ToTheCurrentAssignee_WritesNoActivityAndDoesNotSave()
    {
        var issue = NewIssue();
        issue.AssignTo(AssigneeId, Now);
        GivenIssue("TM-1", issue);

        await Service().AssignAsync("TM-1", new AssignRequest(AssigneeId), ActorId, default);

        _written.ShouldBeEmpty();
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    // ---------------------------------------------------------------- update

    [Fact]
    public async Task UpdateAsync_WithTwoChangedFields_WritesOneActivityPerField()
    {
        GivenIssue("TM-1", NewIssue());

        await Service()
            .UpdateAsync(
                "TM-1",
                NewUpdate(
                    title: Patched<string?>.Sent("Renamed"),
                    storyPoints: Patched<int?>.Sent(5)
                ),
                ActorId,
                default
            );

        _written.Count.ShouldBe(2);
        _written
            .Select(activity => activity.Field)
            .ShouldBe([nameof(Issue.Title), nameof(Issue.StoryPoints)], ignoreOrder: true);
    }

    [Fact]
    public async Task UpdateAsync_WithAnAbsentField_LeavesItUntouched()
    {
        var issue = NewIssue(title: "Original");
        GivenIssue("TM-1", issue);

        var response = await Service()
            .UpdateAsync("TM-1", NewUpdate(storyPoints: Patched<int?>.Sent(3)), ActorId, default);

        // The default Patched<T> is IsSet false, which is what an omitted JSON property leaves behind.
        response.Title.ShouldBe("Original");
        _written.ShouldHaveSingleItem().Field.ShouldBe(nameof(Issue.StoryPoints));
    }

    [Fact]
    public async Task UpdateAsync_WithAnExplicitNullOnAClearableField_ClearsIt()
    {
        var issue = NewIssue();
        issue.UpdateDetails("Ship it", "A description", IssuePriority.Medium, 8, Now);
        GivenIssue("TM-1", issue);

        var response = await Service()
            .UpdateAsync(
                "TM-1",
                NewUpdate(
                    description: Patched<string?>.Sent(null),
                    storyPoints: Patched<int?>.Sent(null)
                ),
                ActorId,
                default
            );

        response.Description.ShouldBeNull();
        response.StoryPoints.ShouldBeNull();
    }

    [Fact]
    public async Task UpdateAsync_WithAnExplicitNullTitle_ThrowsValidation()
    {
        GivenIssue("TM-1", NewIssue());

        // Title has nothing to be cleared to, so a sent null is a bad request rather than an erasure.
        await Should.ThrowAsync<ValidationException>(() =>
            Service()
                .UpdateAsync(
                    "TM-1",
                    NewUpdate(title: Patched<string?>.Sent(null)),
                    ActorId,
                    default
                )
        );
    }

    [Fact]
    public async Task UpdateAsync_WithAnExplicitNullPriority_ThrowsValidation()
    {
        GivenIssue("TM-1", NewIssue());

        // Priority's half of the same rule as Title's, and worth its own case because the two fields
        // are handled by different helpers: swapping Priority onto Or() would compile, pass every other
        // test, and silently turn a sent null into "leave it alone".
        await Should.ThrowAsync<ValidationException>(() =>
            Service()
                .UpdateAsync(
                    "TM-1",
                    NewUpdate(priority: Patched<IssuePriority?>.Sent(null)),
                    ActorId,
                    default
                )
        );
    }

    [Fact]
    public async Task UpdateAsync_WithAPriorityOutsideTheEnum_ThrowsValidation()
    {
        GivenIssue("TM-1", NewIssue());

        await Should.ThrowAsync<ValidationException>(() =>
            Service()
                .UpdateAsync(
                    "TM-1",
                    NewUpdate(priority: Patched<IssuePriority?>.Sent((IssuePriority)99)),
                    ActorId,
                    default
                )
        );
    }

    [Fact]
    public async Task UpdateAsync_WithANegativeStoryPoints_ThrowsValidation()
    {
        GivenIssue("TM-1", NewIssue());

        await Should.ThrowAsync<ValidationException>(() =>
            Service()
                .UpdateAsync(
                    "TM-1",
                    NewUpdate(storyPoints: Patched<int?>.Sent(-1)),
                    ActorId,
                    default
                )
        );
    }

    [Fact]
    public async Task UpdateAsync_WithAWhitespacePaddedTitle_RecordsTheTrimmedValue()
    {
        GivenIssue("TM-1", NewIssue(title: "Original"));

        await Service()
            .UpdateAsync(
                "TM-1",
                NewUpdate(title: Patched<string?>.Sent("  Renamed  ")),
                ActorId,
                default
            );

        // The stored title is trimmed, so the history entry has to be about the trimmed value too -
        // otherwise the trail claims the title became "  Renamed  " and the issue disagrees.
        _written.ShouldHaveSingleItem().NewValue.ShouldBe("Renamed");
    }

    [Fact]
    public async Task UpdateAsync_ThatChangesNothing_WritesNoActivityAndDoesNotSave()
    {
        var issue = NewIssue(title: "Original");
        GivenIssue("TM-1", issue);
        var before = issue.UpdatedAt;

        await Service()
            .UpdateAsync(
                "TM-1",
                NewUpdate(title: Patched<string?>.Sent("Original")),
                ActorId,
                default
            );

        // UpdatedAt is the assertion that matters: bumping it on a no-op PATCH would reorder the issue
        // in any UpdatedAt view and add a history entry saying a field went from a value to itself.
        issue.UpdatedAt.ShouldBe(before);
        _written.ShouldBeEmpty();
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    // -------------------------------------------------------------- activity

    [Fact]
    public async Task ListActivityAsync_ForAKnownIssue_EnvelopesTheEntries()
    {
        var issue = NewIssue();
        GivenIssue("TM-1", issue);
        _activities
            .Setup(repository =>
                repository.ListForIssueAsync(issue.Id, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync([Activity.Created(issue.Id, ActorId, Now)]);

        var response = await Service().ListActivityAsync("TM-1", CancellationToken.None);

        response.TotalCount.ShouldBe(1);
        response.Items.ShouldHaveSingleItem().Field.ShouldBe(Activity.CreatedField);
    }

    // ----------------------------------------------------------------- setup

    private IssueService Service() =>
        new(
            _issues.Object,
            _projects.Object,
            _activities.Object,
            _users.Object,
            _unitOfWork.Object,
            new FixedClock(Now),
            NullLogger<IssueService>.Instance
        );

    private void GivenProject(Project project) =>
        _projects
            .Setup(repository =>
                repository.GetByKeyForUpdateAsync(project.Key, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(project);

    // An unconfigured Moq repository already returns null, which the service reads as "not found" -
    // so the null case is passed explicitly to say the absence is the scenario rather than an
    // unfinished arrangement.
    private void GivenIssue(string key, Issue? issue) =>
        _issues
            .Setup(repository => repository.GetByKeyAsync(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(issue);

    private void GivenUserExists(Guid id) =>
        _users
            .Setup(repository => repository.ExistsAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

    private static Project NewProject() => Project.Create(ProjectId, "TM", "TicketManager");

    private static Issue NewIssue(IssueType type = IssueType.Task, string title = "Ship it") =>
        Issue.Create(
            "TM-1",
            ProjectId,
            type,
            title,
            description: null,
            IssuePriority.Medium,
            ActorId,
            parentType: null,
            parentId: null,
            Now
        );

    private static CreateIssueRequest NewRequest(
        string? projectKey = "TM",
        IssueType? type = IssueType.Task,
        string? title = "Ship it",
        IssuePriority? priority = IssuePriority.High,
        string? parentKey = null
    ) => new(projectKey, type, title, Description: null, priority, parentKey);

    private static UpdateIssueRequest NewUpdate(
        Patched<string?> title = default,
        Patched<string?> description = default,
        Patched<IssuePriority?> priority = default,
        Patched<int?> storyPoints = default
    ) => new(title, description, priority, storyPoints);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
