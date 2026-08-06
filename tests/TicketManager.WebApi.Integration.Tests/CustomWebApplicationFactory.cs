using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TicketManager.Application.Users;

namespace TicketManager.WebApi.Integration.Tests;

public class CustomWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
    // Exposed as properties rather than configured inside the factory, which is what lets each test
    // state its own expectations without needing a factory subclass per scenario.
    public Mock<IUserRepository> UserRepositoryMock { get; } = new();

    // Program.cs reads configuration inside WebApplication.CreateBuilder, which runs before any
    // factory hook, so the environment has to already be set by then — ConfigureWebHost is too late
    // for that read. A static constructor sets it once per process. An instance constructor paired
    // with a Dispose that clears it races under xUnit's parallel execution: one factory's teardown
    // blanks the variable while another is still booting.
    static CustomWebApplicationFactory()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "IntegrationTest");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTest");

        // The type argument is spelled out rather than inferred. Inference would take it from the
        // argument's static type, so passing a concrete implementation here would silently register
        // under that instead of the interface the app resolves - and every test would still compile.
        builder.ConfigureTestServices(services =>
            Replace<IUserRepository>(services, UserRepositoryMock.Object)
        );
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
