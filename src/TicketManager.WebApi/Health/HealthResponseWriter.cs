using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TicketManager.WebApi.Health;

internal sealed record HealthCheckResponse(string Status, long ElapsedMs, string? Detail);

internal sealed record HealthResponse(
    string Status,
    IReadOnlyDictionary<string, HealthCheckResponse> Checks
);

internal static class HealthResponseWriter
{
    // Drop Detail when a check supplies no description: the shape published in
    // docs/ops-runbook.md carries detail only where there is something to say.
    private static readonly JsonSerializerOptions SerializerOptions = new(
        JsonSerializerDefaults.Web
    )
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static Task WriteAsync(HttpContext context, HealthReport report)
    {
        var response = new HealthResponse(
            report.Status.ToString(),
            report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new HealthCheckResponse(
                    entry.Value.Status.ToString(),
                    (long)entry.Value.Duration.TotalMilliseconds,
                    entry.Value.Description
                )
            )
        );

        return context.Response.WriteAsJsonAsync(
            response,
            SerializerOptions,
            context.RequestAborted
        );
    }
}
