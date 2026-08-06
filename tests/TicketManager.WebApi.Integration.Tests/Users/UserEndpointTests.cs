using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TicketManager.Application.Common;
using TicketManager.Application.Users;
using TicketManager.Domain.Users;

namespace TicketManager.WebApi.Integration.Tests.Users;

public class UserEndpointTests : IntegrationTestBase
{
    [Fact]
    public async Task List_WithoutAToken_Returns401AsProblemDetailsCarryingATraceId()
    {
        var response = await UnauthorizedClient.GetAsync("/api/v1/users");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        document.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task List_WithAToken_ReturnsTheUsersInsideTheEnvelope()
    {
        Factory
            .UserRepositoryMock.Setup(r => r.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([TestUsers.Admin(), Bob()]);

        var response = await AuthorizedClient.GetAsync("/api/v1/users");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<PagedResponse<UserResponse>>();
        body!
            .Items.Select(user => user.Email)
            .ShouldBe([TestUsers.AdminEmail, "bob@ticketmanager.local"]);
        body.TotalCount.ShouldBe(2);
    }

    private static User Bob() =>
        User.Create(
            new Guid("0199a000-0000-7000-8000-000000000002"),
            "bob@ticketmanager.local",
            "Bob Baker",
            "100000.c2FsdA==.aGFzaA=="
        );
}
