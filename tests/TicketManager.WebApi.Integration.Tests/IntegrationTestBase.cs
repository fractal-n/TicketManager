namespace TicketManager.WebApi.Integration.Tests;

public abstract class IntegrationTestBase : IDisposable
{
    private readonly CustomWebApplicationFactory<Program> _factory = new();

    // One factory per test, not a shared collection fixture: xUnit builds the test class once per
    // test method, so this is what keeps each test's state its own and produces no failures that
    // depend on execution order. It boots in-process against no database, so the cost is
    // milliseconds - which is the answer to the objection that booting a host per test is expensive.
    protected IntegrationTestBase()
    {
        Client = _factory.CreateClient();
    }

    protected HttpClient Client { get; }

    public void Dispose()
    {
        Client.Dispose();
        _factory.Dispose();
    }
}
