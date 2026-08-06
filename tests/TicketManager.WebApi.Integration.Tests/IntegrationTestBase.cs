using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using TicketManager.Application.Auth;
using TicketManager.Domain.Users;

namespace TicketManager.WebApi.Integration.Tests;

public abstract class IntegrationTestBase : IDisposable
{
    // One factory per test, not a shared collection fixture: xUnit builds the test class once per
    // test method, so this is what keeps each test's state its own and produces no failures that
    // depend on execution order. It boots in-process against no database, so the cost is
    // milliseconds - which is the answer to the objection that booting a host per test is expensive.
    protected IntegrationTestBase()
    {
        Factory = new CustomWebApplicationFactory<Program>();

        UnauthorizedClient = Factory.CreateClient();

        AuthorizedClient = Factory.CreateClient();
        AuthorizedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TokenFor(TestUsers.Admin())
        );
    }

    protected CustomWebApplicationFactory<Program> Factory { get; }

    protected HttpClient AuthorizedClient { get; }

    protected HttpClient UnauthorizedClient { get; }

    // Minted by the application's own issuer against the IntegrationTest signing key, so [Authorize],
    // the fallback policy and the claim names are genuinely exercised rather than bypassed by a
    // test-only authentication handler. That matters because the actor id is read from the principal.
    private string TokenFor(User user) =>
        Factory.Services.GetRequiredService<IAccessTokenIssuer>().Issue(user).Value;

    public void Dispose()
    {
        AuthorizedClient.Dispose();
        UnauthorizedClient.Dispose();
        Factory.Dispose();
        GC.SuppressFinalize(this);
    }
}
