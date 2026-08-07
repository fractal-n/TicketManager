using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using TicketManager.Application.Users;

namespace TicketManager.WebApi.Integration.Tests.Auth;

public class AuthEndpointTests : IntegrationTestBase
{
    [Fact]
    public async Task Login_WithSeededCredentials_ReturnsATokenForThatUser()
    {
        // The stored hash comes from the real PasswordHasher, so this one test carries the whole
        // chain: Hash wrote it, Verify reads it back, and the issuer signs a token off the result.
        GivenTheAdminExists();

        var response = await UnauthorizedClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { email = TestUsers.AdminEmail, password = TestUsers.AdminPassword }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await ReadJson(response);
        body.GetProperty("accessToken").GetString().ShouldNotBeNullOrWhiteSpace();
        body.GetProperty("user").GetProperty("id").GetGuid().ShouldBe(TestUsers.AdminId);
    }

    [Fact]
    public async Task Login_WithTheWrongPassword_Returns401AsProblemDetailsCarryingATraceId()
    {
        GivenTheAdminExists();

        var response = await UnauthorizedClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { email = TestUsers.AdminEmail, password = "not-the-seeded-password" }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        // The correlation id is what lets a failing request name its own log line - step 3 to 4 of
        // the loop in docs/ops-runbook.md. Regressing it quietly breaks the whole diagnostic story,
        // so it is asserted rather than assumed.
        var body = await ReadJson(response);
        body.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Login_WithAnUnknownEmail_Returns401()
    {
        // The repository mock is left unconfigured, which returns null - the "no such user" case.
        var response = await UnauthorizedClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { email = "nobody@ticketmanager.local", password = TestUsers.AdminPassword }
        );

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("{\"email\":\"alice@ticketmanager.local\"}")]
    [InlineData("{\"password\":\"Password123!\"}")]
    [InlineData("{}")]
    public async Task Login_WithAnIncompleteBody_Returns401RatherThanCrashing(string body)
    {
        GivenTheAdminExists();

        // Well-formed JSON that omits a field binds with nulls, because System.Text.Json does not
        // enforce non-nullable reference types. Before the guard in AuthService this reached Trim()
        // or Pbkdf2() and answered 500 - on the one endpoint whose entire job is to answer 401, and
        // with no traceId, so the failure could not even be traced.
        var response = await UnauthorizedClient.PostAsync(
            "/api/v1/auth/login",
            new StringContent(body, Encoding.UTF8, "application/json")
        );

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_WithAToken_ReturnsTheIdentityCarriedInTheClaims()
    {
        // No repository involvement at all: this reads sub, email and name straight off the
        // principal. It is the test that catches JwtBearer remapping `sub` to
        // ClaimTypes.NameIdentifier, which validates fine and then yields nothing.
        var response = await AuthorizedClient.GetAsync("/api/v1/auth/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<UserResponse>();
        body!.Id.ShouldBe(TestUsers.AdminId);
        body.Email.ShouldBe(TestUsers.AdminEmail);
        body.DisplayName.ShouldBe(TestUsers.AdminDisplayName);
    }

    [Fact]
    public async Task Me_WithoutAToken_Returns401()
    {
        var response = await UnauthorizedClient.GetAsync("/api/v1/auth/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DevToken_OutsideDevelopment_Returns404BecauseTheRouteDoesNotExist()
    {
        // Absent beats forbidden. This tier runs as IntegrationTest, so the endpoint was never
        // registered - a 403 here would mean it exists and is merely refusing, which is one
        // misconfiguration away from being reachable.
        var response = await UnauthorizedClient.GetAsync("/api/v1/auth/dev-token");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UnknownRoute_Returns404RatherThanAnAuthChallenge()
    {
        // Guards the MapFallback in Program.cs. ASP.NET Core applies the fallback authorization
        // policy to requests that match no endpoint at all, so without that line this answers 401 -
        // and docs/ops-runbook.md would then send anyone with a typo'd path chasing a token problem.
        var response = await UnauthorizedClient.GetAsync("/api/v1/no-such-thing");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/board")]
    [InlineData("/issues/TM-7")]
    [InlineData("/thing.json")]
    public async Task UnmatchedNonApiPath_WithNoWebRoot_Returns404NotAnAuthChallenge(string path)
    {
        // The SPA fallback's OTHER half. This tier has no wwwroot, so index.html is not there to
        // serve and 404 is the right answer here - the point being that it is 404 rather than the
        // 401 an unmatched path answered before any fallback existed. Served from the container,
        // these three are 200; scripts/verify.ps1 owns that half, because only a real build has a
        // file to find.
        //
        // /thing.json is the dotted case: the one-argument MapFallbackToFile overload constrains
        // its route to {*path:nonfile}, which would leave this matching nothing at all.
        var response = await UnauthorizedClient.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private void GivenTheAdminExists() =>
        Factory
            .UserRepositoryMock.Setup(r =>
                r.GetByEmailAsync(TestUsers.AdminEmail, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(TestUsers.Admin());

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }
}
