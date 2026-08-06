using System.Net;
using System.Text.Json;

namespace TicketManager.WebApi.Integration.Tests.Health;

// Deliberately on UnauthorizedClient. Both endpoints are carve-outs from the fallback authorization
// policy, so these also assert that AllowAnonymous is still on them - drop it and the compose
// healthcheck starts failing, which presents as an unhealthy container rather than an auth change.
public class HealthEndpointTests : IntegrationTestBase
{
    [Fact]
    public async Task GetHealth_WithNoChecksRegistered_Returns200AndAnEmptyChecksObject()
    {
        var response = await UnauthorizedClient.GetAsync("/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ParseBody(response);
        body.GetProperty("status").GetString().ShouldBe("Healthy");
        body.GetProperty("checks").EnumerateObject().ShouldBeEmpty();
    }

    [Fact]
    public async Task GetAlive_WhenTheProcessIsAnswering_Returns200()
    {
        var response = await UnauthorizedClient.GetAsync("/alive");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ParseBody(response);
        body.GetProperty("status").GetString().ShouldBe("Healthy");
    }

    private static async Task<JsonElement> ParseBody(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }
}
