using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketManager.WebApi.Health;

namespace TicketManager.WebApi.Tests.Health;

public class HealthResponseWriterTests
{
    [Fact]
    public async Task WriteAsync_WithAHealthyCheck_ReportsItsStatusAndElapsed()
    {
        var report = ReportOf(
            ("database", HealthStatus.Healthy, null, TimeSpan.FromMilliseconds(4))
        );

        var body = await WriteAndParse(report);

        body.GetProperty("status").GetString().ShouldBe("Healthy");
        var database = body.GetProperty("checks").GetProperty("database");
        database.GetProperty("status").GetString().ShouldBe("Healthy");
        database.GetProperty("elapsedMs").GetInt64().ShouldBe(4);
    }

    [Fact]
    public async Task WriteAsync_WithAnUnhealthyCheck_CarriesItsDetail()
    {
        var report = ReportOf(
            ("migrations", HealthStatus.Unhealthy, "Pending: AddIssueLabels", TimeSpan.Zero)
        );

        var body = await WriteAndParse(report);

        body.GetProperty("status").GetString().ShouldBe("Unhealthy");
        body.GetProperty("checks")
            .GetProperty("migrations")
            .GetProperty("detail")
            .GetString()
            .ShouldBe("Pending: AddIssueLabels");
    }

    [Fact]
    public async Task WriteAsync_WhenACheckHasNoDescription_OmitsDetailEntirely()
    {
        var report = ReportOf(
            ("database", HealthStatus.Healthy, null, TimeSpan.FromMilliseconds(1))
        );

        var body = await WriteAndParse(report);

        body.GetProperty("checks")
            .GetProperty("database")
            .TryGetProperty("detail", out _)
            .ShouldBeFalse();
    }

    [Fact]
    public async Task WriteAsync_WithNoChecksRegistered_WritesAnEmptyChecksObject()
    {
        // No entries, and the status is derived rather than asserted into place - which is what the
        // running app does today, since TM-002 registers no checks at all.
        var report = ReportOf();

        var body = await WriteAndParse(report);

        body.GetProperty("status").GetString().ShouldBe("Healthy");
        body.GetProperty("checks").EnumerateObject().ShouldBeEmpty();
    }

    private static HealthReport ReportOf(
        params (string Name, HealthStatus Status, string? Description, TimeSpan Duration)[] checks
    )
    {
        var entries = checks.ToDictionary(
            check => check.Name,
            check => new HealthReportEntry(
                check.Status,
                check.Description,
                check.Duration,
                exception: null,
                data: null
            )
        );

        return new HealthReport(entries, TimeSpan.Zero);
    }

    private static async Task<JsonElement> WriteAndParse(HealthReport report)
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };

        await HealthResponseWriter.WriteAsync(context, report);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);

        // Clone detaches the element from the document being disposed on return.
        return document.RootElement.Clone();
    }
}
