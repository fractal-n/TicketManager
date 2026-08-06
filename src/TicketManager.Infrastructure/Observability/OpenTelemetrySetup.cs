using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace TicketManager.Infrastructure.Observability;

// Traces and metrics over OTLP to the standalone Aspire dashboard. This is the human channel: rich,
// but a browser UI with no query API, which is why the console and file sinks are not redundant with
// it. See docs/ops-runbook.md.
public static class OpenTelemetrySetup
{
    public static IServiceCollection AddObservability(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        // The exporter reads OTEL_EXPORTER_OTLP_ENDPOINT and OTEL_SERVICE_NAME itself; this only
        // asks whether anything is listening. Compose sets it, the test host and a bare `dotnet run`
        // do not, so neither spends every request retrying a connection to a collector that is not
        // there.
        if (string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            return services;
        }

        services
            .AddOpenTelemetry()
            .WithTracing(tracing =>
                tracing
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !ProbePaths.Matches(context.Request.Path)
                    )
                    // Npgsql emits its own spans, and without this the dashboard timeline shows a
                    // request's total duration with no way to see how much of it was the query.
                    .AddNpgsql()
                    .AddOtlpExporter()
            )
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddOtlpExporter());

        return services;
    }
}
