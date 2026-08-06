using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;

namespace TicketManager.WebApi.Integration.Tests.Issues;

// Critical paths only, per docs/testing-guide.md: the happy path plus the failure modes that matter,
// and the two over-posting attempts that cannot be proven by reading a DTO.
public class IssueEndpointTests : IntegrationTestBase
{
    // ---------------------------------------------------------------- create

    [Fact]
    public async Task Create_WithAValidBody_Returns201WithTheKeyInLocation()
    {
        GivenProject();

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues",
            new
            {
                projectKey = "TM",
                type = "Task",
                title = "Ship the board",
            }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var issue = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        issue!.Key.ShouldBe("TM-1");
        response.Headers.Location!.ToString().ShouldBe("/api/v1/issues/TM-1");
    }

    [Fact]
    public async Task Create_Always_WritesACreatedActivity()
    {
        GivenProject();

        await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues",
            new
            {
                projectKey = "TM",
                type = "Task",
                title = "Ship the board",
            }
        );

        // Verified deliberately: writing the audit row IS the behaviour under test here, not an
        // implementation detail of the service.
        var activity = Factory.WrittenActivities.ShouldHaveSingleItem();
        activity.Field.ShouldBe(Domain.Activities.Activity.CreatedField);
        activity.ActorId.ShouldBe(TestUsers.AdminId);
    }

    [Fact]
    public async Task Create_WithAForgedReporterIdInTheBody_IgnoresItAndUsesTheToken()
    {
        GivenProject();
        var forged = Guid.CreateVersion7();

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues",
            new
            {
                projectKey = "TM",
                type = "Task",
                title = "Ship the board",
                reporterId = forged,
                actorId = forged,
            }
        );

        // The contract carries no reporter field, so System.Text.Json discards both properties without
        // a word. That silence is exactly why this needs a test: nothing in the DTO, the status code or
        // the response distinguishes "ignored" from "honoured".
        var issue = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        issue!.ReporterId.ShouldBe(TestUsers.AdminId);
        issue.ReporterId.ShouldNotBe(forged);

        Factory.WrittenActivities.ShouldHaveSingleItem().ActorId.ShouldBe(TestUsers.AdminId);
    }

    [Fact]
    public async Task Create_WithNoTitle_Returns400CarryingATraceId()
    {
        GivenProject();

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues",
            new { projectKey = "TM", type = "Task" }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // The traceId matters as much as the status. A 400 written by TypedResults.Problem would skip
        // IProblemDetailsService and arrive without one, breaking the log correlation every error
        // response is supposed to offer - which is why validation throws instead.
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        problem!.Extensions.ShouldContainKey("traceId");
        problem.Detail.ShouldContain("title");
    }

    // ------------------------------------------------------------ transition

    [Fact]
    public async Task Transition_ToALegalStatus_Returns200AndWritesAStatusActivity()
    {
        GivenIssue(TestIssues.Issue(status: IssueStatus.Todo));

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "InProgress" }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var issue = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        issue!.Status.ShouldBe(IssueStatus.InProgress);

        Factory.WrittenActivities.ShouldHaveSingleItem().Field.ShouldBe(nameof(Issue.Status));
    }

    [Fact]
    public async Task Transition_ToAForbiddenStatus_Returns409NamingBothStates()
    {
        GivenIssue(TestIssues.Issue(status: IssueStatus.Backlog));

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "Done" }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);

        // Asserting on both state names rather than the whole sentence: the message has to stay
        // diagnostic, but its exact wording is allowed to change.
        problem!.Detail.ShouldContain(nameof(IssueStatus.Backlog));
        problem.Detail.ShouldContain(nameof(IssueStatus.Done));

        // Every error response carries the TraceId - it is what lets a failing request name its own log
        // line. This is the assertion that proves the *exception* half of that loop, which nothing did
        // before this unit.
        problem.Extensions.ShouldContainKey("traceId");

        Factory.WrittenActivities.ShouldBeEmpty();
    }

    [Fact]
    public async Task Transition_WithAForgedActorIdInTheBody_AttributesTheActivityToTheToken()
    {
        GivenIssue(TestIssues.Issue(status: IssueStatus.Todo));

        await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "InProgress", actorId = Guid.CreateVersion7() }
        );

        // The test that keeps the activity trail non-spoofable, so it is worth its own case.
        Factory.WrittenActivities.ShouldHaveSingleItem().ActorId.ShouldBe(TestUsers.AdminId);
    }

    [Theory]
    [InlineData("""{"toStatus":"Sideways"}""")]
    [InlineData("""{"toStatus":7.5}""")]
    [InlineData("""{"toStatus":""")]
    public async Task Transition_WithABodyThatCannotBind_Returns400NotAnUnhandled500(string body)
    {
        GivenIssue(TestIssues.Issue(status: IssueStatus.Todo));

        var response = await AuthorizedClient.PostAsync(
            "/api/v1/issues/TM-1/transition",
            JsonContent(body)
        );

        // A regression guard, and it guards against something this unit caused. These fail inside
        // System.Text.Json while binding the parameter, so they never reach the service's Enum.IsDefined
        // check - they surface as BadHttpRequestException, which already carries a 400. Registering
        // UseExceptionHandler put ApiExceptionHandler in front of the framework's own handling, and
        // until it recognised that exception every malformed body answered 500. scripts/verify.ps1
        // found it; nothing here did, because every other test in this file sends a well-formed body.
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        problem!.Extensions.ShouldContainKey("traceId");
    }

    [Fact]
    public async Task Transition_WithoutAToken_Returns401()
    {
        var response = await UnauthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "Todo" }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------- get

    [Fact]
    public async Task Get_ForAnUnknownKey_Returns404CarryingATraceId()
    {
        // The mock returns null unconfigured, which is what the service reads as "not found" - passed
        // explicitly so the absence reads as the scenario rather than an unfinished arrangement.
        GivenIssue(null);

        var response = await AuthorizedClient.GetAsync("/api/v1/issues/TM-404");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        problem!.Detail.ShouldContain("TM-404");
        problem.Extensions.ShouldContainKey("traceId");
    }

    // ---------------------------------------------------------------- assign

    [Fact]
    public async Task Assign_ToAKnownUser_Returns200AndWritesAnAssigneeActivity()
    {
        GivenIssue(TestIssues.Issue());
        Factory
            .UserRepositoryMock.Setup(repository =>
                repository.ExistsAsync(TestUsers.AdminId, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(true);

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/assign",
            new { assigneeId = TestUsers.AdminId }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var issue = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        issue!.AssigneeId.ShouldBe(TestUsers.AdminId);

        Factory.WrittenActivities.ShouldHaveSingleItem().Field.ShouldBe(nameof(Issue.AssigneeId));
    }

    [Fact]
    public async Task Assign_ToAnUnknownUser_Returns404RatherThan500()
    {
        GivenIssue(TestIssues.Issue());
        var unknown = Guid.CreateVersion7();

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/assign",
            new { assigneeId = unknown }
        );

        // Without the existence check the Restrict foreign key on assignee_id would abort the save and
        // this would be an unhandled 500 - a defect-shaped answer to a request that has a correct one.
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        problem!.Detail.ShouldContain(unknown.ToString());
    }

    // ---------------------------------------------------------------- update

    [Fact]
    public async Task Update_WithAnAbsentProperty_LeavesThatFieldUntouched()
    {
        GivenIssue(TestIssues.Issue(title: "Original"));

        var response = await AuthorizedClient.PatchAsJsonAsync(
            "/api/v1/issues/TM-1",
            new { storyPoints = 5 }
        );

        var issue = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        issue!.Title.ShouldBe("Original");
        issue.StoryPoints.ShouldBe(5);
    }

    [Fact]
    public async Task Update_WithAnExplicitNull_ClearsThatField()
    {
        var issue = TestIssues.Issue();
        issue.UpdateDetails("Ship the board", "A description", IssuePriority.Medium, 8, default);
        GivenIssue(issue);

        // Sent as raw JSON rather than an anonymous object, because an anonymous object with a null
        // property serialises to the same thing but reads as though it might be omitted. The whole
        // point of the case is that the property is present and null.
        var response = await AuthorizedClient.PatchAsync(
            "/api/v1/issues/TM-1",
            JsonContent("""{"description":null,"storyPoints":null}""")
        );

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var updated = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        updated!.Description.ShouldBeNull();
        updated.StoryPoints.ShouldBeNull();
    }

    [Fact]
    public async Task Update_WithAStatusInTheBody_IgnoresItAndLeavesTheWorkflowInCharge()
    {
        GivenIssue(TestIssues.Issue(status: IssueStatus.Backlog));

        var response = await AuthorizedClient.PatchAsync(
            "/api/v1/issues/TM-1",
            JsonContent("""{"status":"Done","title":"Renamed"}""")
        );

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        // The one over-posting case that would silently defeat this whole unit: a PATCH able to set
        // Status would reach Done from Backlog without consulting the transition table, without a 409,
        // and without a Status history entry. UpdateIssueRequest carries no Status property, so the
        // field is discarded - and only an assertion on the *outcome* can show that.
        var issue = await response.Content.ReadFromJsonAsync<IssueResponse>(Json);
        issue!.Status.ShouldBe(IssueStatus.Backlog);
        issue.Title.ShouldBe("Renamed");

        Factory
            .WrittenActivities.ShouldHaveSingleItem()
            .Field.ShouldBe(nameof(Domain.Issues.Issue.Title));
    }

    // ----------------------------------------------------------------- setup

    private void GivenProject() =>
        Factory
            .ProjectRepositoryMock.Setup(repository =>
                repository.GetByKeyForUpdateAsync("TM", It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(TestIssues.Project());

    private void GivenIssue(Issue? issue) =>
        Factory
            .IssueRepositoryMock.Setup(repository =>
                repository.GetByKeyAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(issue);

    private static StringContent JsonContent(string json) =>
        new(json, System.Text.Encoding.UTF8, "application/json");
}
