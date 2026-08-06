using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TicketManager.Application.Activities;
using TicketManager.Application.Common;
using TicketManager.Application.Issues;
using TicketManager.Application.Projects;
using TicketManager.Application.Users;
using TicketManager.Domain.Activities;

namespace TicketManager.WebApi.Integration.Tests;

public class CustomWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
    // Exposed as properties rather than configured inside the factory, which is what lets each test
    // state its own expectations without needing a factory subclass per scenario.
    public Mock<IUserRepository> UserRepositoryMock { get; } = new();

    public Mock<IIssueRepository> IssueRepositoryMock { get; } = new();

    public Mock<IProjectRepository> ProjectRepositoryMock { get; } = new();

    public Mock<IActivityRepository> ActivityRepositoryMock { get; } = new();

    public Mock<IUnitOfWork> UnitOfWorkMock { get; } = new();

    /// <summary>Every history entry a request staged, in the order the service added them.</summary>
    public List<Activity> WrittenActivities { get; } = [];

    // Program.cs reads configuration inside WebApplication.CreateBuilder, which runs before any
    // factory hook, so the environment has to already be set by then — ConfigureWebHost is too late
    // for that read. A static constructor sets it once per process. An instance constructor paired
    // with a Dispose that clears it races under xUnit's parallel execution: one factory's teardown
    // blanks the variable while another is still booting.
    static CustomWebApplicationFactory()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "IntegrationTest");
    }

    public CustomWebApplicationFactory()
    {
        // Two setups configured here rather than per test, because neither is an expectation about the
        // behaviour under test - they are what makes a mocked seam transparent.
        //
        // Unconfigured, ExecuteInTransactionAsync returns Task.FromResult(null) and every create dies
        // on a null response instead of running the service's own logic. Running the delegate is what
        // the real implementation does either side of BEGIN and COMMIT; the transaction mechanics
        // belong to EF and are proven by scripts/verify.ps1, not here.
        UnitOfWorkMock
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

        // Captured so a test can read what a mutation recorded. Asserting on this list says which
        // entries were written; a Verify with an It.Is predicate says it by elimination and reports a
        // less useful failure.
        ActivityRepositoryMock
            .Setup(repository => repository.Add(It.IsAny<Activity>()))
            .Callback<Activity>(WrittenActivities.Add);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTest");

        // The type argument is spelled out rather than inferred. Inference would take it from the
        // argument's static type, so passing a concrete implementation here would silently register
        // under that instead of the interface the app resolves - and every test would still compile.
        builder.ConfigureTestServices(services =>
        {
            Replace<IUserRepository>(services, UserRepositoryMock.Object);
            Replace<IIssueRepository>(services, IssueRepositoryMock.Object);
            Replace<IProjectRepository>(services, ProjectRepositoryMock.Object);
            Replace<IActivityRepository>(services, ActivityRepositoryMock.Object);
            Replace<IUnitOfWork>(services, UnitOfWorkMock.Object);
        });
    }

    // Remove-then-add rather than a plain Add. appsettings.IntegrationTest.json sets
    // Database:Enabled=false, so AddPersistence never runs and there is usually nothing to remove -
    // but a registration that appears later would otherwise be resolved ahead of the mock, silently,
    // and the tests would start talking to a real repository.
    private static void Replace<TService>(IServiceCollection services, TService instance)
        where TService : class
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(TService)).ToList())
        {
            services.Remove(descriptor);
        }

        services.AddSingleton(instance);
    }
}
