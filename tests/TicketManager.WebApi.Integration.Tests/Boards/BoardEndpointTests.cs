using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using TicketManager.Application.Boards;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;

namespace TicketManager.WebApi.Integration.Tests.Boards;

// Critical paths only. Column shape is already asserted in BoardServiceTests, so what is left for
// this tier is what only a real pipeline shows: routing, the statuses serialising as names rather
// than integers, and the two error responses.
public class BoardEndpointTests : IntegrationTestBase
{
    [Fact]
    public async Task Get_WithAKnownProjectKey_Returns200WithEveryColumnInWorkflowOrder()
    {
        GivenProject();
        GivenIssues(TestIssues.Issue(key: "TM-1", status: IssueStatus.Todo));

        var response = await AuthorizedClient.GetAsync("/api/v1/boards/TM");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var board = await response.Content.ReadFromJsonAsync<BoardResponse>(Json);
        board!.ProjectKey.ShouldBe("TM");
        board
            .Columns.Select(column => column.Status)
            .ShouldBe([
                IssueStatus.Backlog,
                IssueStatus.Todo,
                IssueStatus.InProgress,
                IssueStatus.InReview,
                IssueStatus.Done,
            ]);
    }

    [Fact]
    public async Task Get_WithAKnownProjectKey_SerialisesTheStatusAsItsNameNotItsOrdinal()
    {
        GivenProject();
        GivenIssues(TestIssues.Issue(key: "TM-1", status: IssueStatus.InProgress));

        var body = await AuthorizedClient.GetStringAsync("/api/v1/boards/TM");

        // Read as a string rather than through the typed deserialiser, which would happily accept
        // either shape: the converter is registered globally, so a board is the one place it could be
        // missed and nothing in a strongly-typed assertion would say so.
        body.ShouldContain("\"status\":\"InProgress\"");
        body.ShouldNotContain("\"status\":2");
    }

    [Fact]
    public async Task Get_WhenTheProjectIsUnknown_Returns404CarryingATraceId()
    {
        var response = await AuthorizedClient.GetAsync("/api/v1/boards/ZZ");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        problem!.Detail.ShouldNotBeNull().ShouldContain("ZZ");
        problem.Extensions.ShouldContainKey("traceId");
    }

    [Fact]
    public async Task Get_WithoutAToken_Returns401()
    {
        var response = await UnauthorizedClient.GetAsync("/api/v1/boards/TM");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ----------------------------------------------------------------- setup

    private void GivenProject() =>
        Factory
            .ProjectRepositoryMock.Setup(repository =>
                repository.GetByKeyAsync("TM", It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(TestIssues.Project());

    private void GivenIssues(params Issue[] issues) =>
        Factory
            .IssueRepositoryMock.Setup(repository =>
                repository.ListForBoardAsync(TestIssues.ProjectId, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(issues);
}
