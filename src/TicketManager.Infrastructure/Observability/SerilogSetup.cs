using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.AspNetCore;
using Serilog.Events;
using Serilog.Templates;

namespace TicketManager.Infrastructure.Observability;

// The three sinks in docs/ops-runbook.md: structured JSON on the console for an agent, a rolling file
// that survives container recreation, and - through OpenTelemetry rather than a Serilog sink -
// traces for a human. Logs deliberately do not go over OTLP; that channel carries spans.
public static class SerilogSetup
{
    private const string EfCommandLogger = "Microsoft.EntityFrameworkCore.Database.Command";

    private const string DataProtectionLogger = "Microsoft.AspNetCore.DataProtection";

    // Hand-written rather than CompactJsonFormatter, which emits "@l" and drops the level entirely
    // for Information. docs/ops-runbook.md's diagnostic loop greps '"Level":"Error"' and pipes
    // jq 'select(.Level=="Error")', so compact format would make both silently match nothing.
    // TraceId is top level because step 3 of that loop reads it off a ProblemDetails response and
    // filters the log with it.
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
            // Everything framework-owned drops to Warning. Left at Information, Kestrel and
            // Microsoft.Hosting.Lifetime restate the Listening stage and EF restates Migrations
            // applied, so the five stages arrive surrounded by four lines that repeat them.
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            // Off means silent, not Warning. EF probes __EFMigrationsHistory before it exists and
            // logs that expected miss at Error, so a Warning floor puts two Error lines in a clean
            // boot - which is worse than noise: it teaches the reader that Error lines are ignorable.
            // On, this is the diagnostic for a LINQ expression EF cannot translate, and it has to
            // flip without an image rebuild, which is why it reads configuration rather than a
            // baked-in appsettings value. See docs/ops-runbook.md.
            .MinimumLevel.Override(
                EfCommandLogger,
                configuration.GetValue("Logging:EfSql", false)
                    ? LogEventLevel.Information
                    : LogEventLevel.Fatal
            )
            // Two Warnings on every clean boot - unpersisted keys, no XML encryptor - and both are
            // inapplicable here: AddAuthentication brings DataProtection in, but this API protects
            // nothing with it. There are no cookies, no auth tickets and no antiforgery tokens, and
            // JWTs are signed with the configured symmetric key instead. Left audible, they teach
            // the reader that Warnings in this log are ignorable, which is what makes the real ones
            // invisible. Restore this line the moment anything cookie-based arrives.
            .MinimumLevel.Override(DataProtectionLogger, LogEventLevel.Error)
            .Enrich.FromLogContext()
            .WriteTo.Console(formatter);

        // Absent in the integration-test host, which boots in-process per test and would otherwise
        // spray rolling files into the directory validation evidence is read from.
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

            // The compose healthcheck curls /health every five seconds for the life of the
            // container. At Information that is one line per probe forever, which buries the log
            // an agent greps and the file validation.md quotes from.
            return ProbePaths.Matches(context.Request.Path)
                ? LogEventLevel.Verbose
                : LogEventLevel.Information;
        };
}
