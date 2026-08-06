// Integration test. Critical paths only — happy path plus the failure modes that matter.
// Repositories are Moq'd; nothing touches Postgres. See testing-guide.md for why.

namespace TicketManager.WebApi.Integration.Tests.Issues;

public class IssueTransitionTests : IntegrationTestBase
{
    [Fact]
    public async Task Transition_TodoToInProgress_ReturnsOkAndWritesActivity()
    {
        var issue = TestData.Issue(status: IssueStatus.Todo);
        Factory.IssueRepositoryMock
            .Setup(r => r.GetByKeyAsync("TM-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(issue);

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "InProgress" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<IssueResponse>();
        body!.Status.ShouldBe(IssueStatus.InProgress);

        // Verified deliberately: writing the audit row IS the behaviour under test, not an
        // implementation detail. Do not add Verify calls for interactions that aren't.
        Factory.ActivityRepositoryMock.Verify(
            r => r.Add(It.Is<Activity>(a => a.Field == nameof(Issue.Status))),
            Times.Once);
    }

    [Fact]
    public async Task Transition_BacklogToDone_Returns409WithBothStates()
    {
        Factory.IssueRepositoryMock
            .Setup(r => r.GetByKeyAsync("TM-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestData.Issue(status: IssueStatus.Backlog));

        var response = await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "Done" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        // Asserting on both state names, not the whole sentence: the message must stay
        // diagnostic, but its exact wording is allowed to change.
        problem!.Detail.ShouldContain("Backlog");
        problem.Detail.ShouldContain("Done");

        // Every error response carries the TraceId — it is what lets a failing request
        // name its own log line. Regressing this quietly breaks the whole diagnostic loop.
        problem.Extensions.ShouldContainKey("traceId");
    }

    [Fact]
    public async Task Transition_WithoutAuth_Returns401()
    {
        var response = await UnauthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "Todo" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Transition_ActorIsTakenFromTokenNotBody()
    {
        Factory.IssueRepositoryMock
            .Setup(r => r.GetByKeyAsync("TM-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestData.Issue(status: IssueStatus.Todo));

        // A forged actorId in the body must be ignored. This is the test that keeps the
        // activity trail non-spoofable, so it is worth its own case.
        await AuthorizedClient.PostAsJsonAsync(
            "/api/v1/issues/TM-1/transition",
            new { toStatus = "InProgress", actorId = Guid.NewGuid() });

        Factory.ActivityRepositoryMock.Verify(
            r => r.Add(It.Is<Activity>(a => a.ActorId == TestUsers.AdminId)),
            Times.Once);
    }
}

// ---------------------------------------------------------------------------
// Factory: boots the API in-process with every repository replaced by a mock.

public class CustomWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
    public Mock<IIssueRepository> IssueRepositoryMock { get; } = new();
    public Mock<IProjectRepository> ProjectRepositoryMock { get; } = new();
    public Mock<IActivityRepository> ActivityRepositoryMock { get; } = new();
    public Mock<IUnitOfWork> UnitOfWorkMock { get; } = new();

    // Static, so it runs once per process and is never unset. The variable is needed
    // because Program.cs reads configuration before WebApplicationFactory's hooks run,
    // but it is process-wide state: setting it per instance and clearing it on Dispose
    // lets one factory's teardown blank the variable while another is still booting.
    static CustomWebApplicationFactory() =>
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "IntegrationTest");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTest");

        builder.ConfigureTestServices(services =>
        {
            Replace<IIssueRepository>(services, IssueRepositoryMock.Object);
            Replace<IProjectRepository>(services, ProjectRepositoryMock.Object);
            Replace<IActivityRepository>(services, ActivityRepositoryMock.Object);
            Replace<IUnitOfWork>(services, UnitOfWorkMock.Object);

            // The real DbContext is registered by Infrastructure and would try to reach
            // Postgres on first resolve. Nothing in these tests needs it.
            RemoveService<AppDbContext>(services);

            // A hosted service starting mid-test does work nobody asked for and produces
            // failures that look like product bugs.
            RemoveHostedService<SeedHostedService>(services);
        });
    }

    // No Dispose override. ASPNETCORE_ENVIRONMENT is set once in the static constructor
    // and deliberately left in place — see the comment there.

    private static void Replace<TService>(IServiceCollection services, object instance)
        where TService : class
    {
        RemoveService<TService>(services);
        services.AddSingleton(typeof(TService), instance);
    }

    private static void RemoveService<TService>(IServiceCollection services)
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(TService)).ToList())
            services.Remove(d);
    }

    private static void RemoveHostedService<THostedService>(IServiceCollection services)
        where THostedService : class, IHostedService
    {
        foreach (var d in services
            .Where(d => d.ServiceType == typeof(IHostedService)
                     && d.ImplementationType == typeof(THostedService))
            .ToList())
            services.Remove(d);
    }

}

// ---------------------------------------------------------------------------

public abstract class IntegrationTestBase : IDisposable
{
    protected CustomWebApplicationFactory<Program> Factory { get; }
    protected HttpClient AuthorizedClient { get; }
    protected HttpClient UnauthorizedClient { get; }

    protected IntegrationTestBase()
    {
        // A fresh factory per test, not a shared collection fixture. xUnit constructs the
        // test class once per test method, so this is what gives each test its own mocks —
        // a shared factory leaks Setup calls between tests and the failures it produces
        // depend on execution order. Boot is in-process with no database, so the cost is
        // milliseconds; ordering-dependent tests are not worth saving them.
        Factory = new CustomWebApplicationFactory<Program>();

        UnauthorizedClient = Factory.CreateClient();

        // A real token from the real issuer against the test signing key, so [Authorize],
        // policies and ClaimsPrincipal are genuinely exercised rather than bypassed —
        // which matters because ActorId is read from the principal.
        AuthorizedClient = Factory.CreateClient();
        AuthorizedClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.ForAdmin());
    }

    public void Dispose()
    {
        AuthorizedClient.Dispose();
        UnauthorizedClient.Dispose();
        Factory.Dispose();
        GC.SuppressFinalize(this);
    }
}
