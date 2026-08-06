using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TicketManager.WebApi.Integration.Tests;

public class CustomWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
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
    }
}
