using System.Net;
using System.Text.Json;

namespace TicketManager.WebApi.Integration.Tests.Health;

public class HealthEndpointTests : IntegrationTestBase
{
    [Fact]
    public async Task GetHealth_WithNoChecksRegistered_Returns200AndAnEmptyChecksObject()
    {
        var response = await Client.GetAsync("/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ParseBody(response);
        body.GetProperty("status").GetString().ShouldBe("Healthy");
        body.GetProperty("checks").EnumerateObject().ShouldBeEmpty();
    }

    [Fact]
    public async Task GetAlive_WhenTheProcessIsAnswering_Returns200()
    {
        var response = await Client.GetAsync("/alive");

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
