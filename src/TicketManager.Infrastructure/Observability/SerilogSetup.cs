using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.AspNetCore;
using Serilog.Events;
using Serilog.Templates;

namespace TicketManager.Infrastructure.Observability;

// Sinks: docs/ops-runbook.md. Logs don't go over OTLP - that channel carries traces instead.
public static class SerilogSetup
{
    private const string EfCommandLogger = "Microsoft.EntityFrameworkCore.Database.Command";

    private const string DataProtectionLogger = "Microsoft.AspNetCore.DataProtection";

    // Not CompactJsonFormatter: it drops Information's level and breaks ops-runbook.md's error
    // grep. TraceId is top-level because the diagnostic loop filters on it.
    private const string JsonTemplate =
        "{ {Timestamp: @t, Level: @l, Message: @m, TraceId: @tr, SpanId: @sp, "
        + "Exception: @x, ..@p} }\n";

    public static ILogger CreateBootstrapLogger() =>
        new LoggerConfiguration()
            .WriteTo.Console(new ExpressionTemplate(JsonTemplate))
            .CreateBootstrapLogger();

    public static ILogger CreateLogger(IConfiguration configuration)
    {
        var formatter = new ExpressionTemplate(JsonTemplate);
        var minimumLevel = configuration.GetValue(
            "Observability:MinimumLevel",
            LogEventLevel.Information
        );

        var logger = new LoggerConfiguration()
            .MinimumLevel.Is(minimumLevel)
            // Kestrel/Lifetime and EF otherwise repeat the boot stages already logged.
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            // Fatal, not Warning, and read from configuration so it flips without a rebuild.
            // -> docs/coding-standards.md § EF Core SQL logging
            .MinimumLevel.Override(
                EfCommandLogger,
                configuration.GetValue("Logging:EfSql", false)
                    ? LogEventLevel.Information
                    : LogEventLevel.Fatal
            )
            // DataProtection's two boot Warnings (unpersisted keys, no encryptor) don't apply here:
            // JWTs use the configured key, not cookies. Restore once anything cookie-based arrives.
            .MinimumLevel.Override(DataProtectionLogger, LogEventLevel.Error)
            .Enrich.FromLogContext()
            .WriteTo.Console(formatter);

        // Absent in the integration-test host, which would spray files into logs/.
        var logFilePath = configuration["Observability:LogFilePath"];

        if (!string.IsNullOrWhiteSpace(logFilePath))
        {
            logger.WriteTo.File(formatter, logFilePath, rollingInterval: RollingInterval.Day);
        }

        return logger.CreateLogger();
    }

    // The one outcome line per request that docs/coding-standards.md keeps out of handler code.
    public static void RequestLogging(RequestLoggingOptions options) =>
        options.GetLevel = (context, _, exception) =>
        {
            if (exception is not null || context.Response.StatusCode >= 500)
            {
                return LogEventLevel.Error;
            }

            // Compose curls /health every 5s forever; at Information that buries the real log.
            return ProbePaths.Matches(context.Request.Path)
                ? LogEventLevel.Verbose
                : LogEventLevel.Information;
        };
}
