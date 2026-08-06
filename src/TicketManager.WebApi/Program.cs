using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration.Json;
using Scalar.AspNetCore;
using Serilog;
using TicketManager.Infrastructure;
using TicketManager.Infrastructure.Observability;
using TicketManager.Infrastructure.Persistence;
using TicketManager.WebApi.Health;

// Serilog cannot read IConfiguration before the builder exists, and a malformed appsettings.json
// throws inside CreateBuilder. The bootstrap logger is what gives that one window a structured line
// naming its stage, rather than an unformatted stack from the runtime.
Log.Logger = SerilogSetup.CreateBootstrapLogger();

WebApplicationBuilder builder;

try
{
    builder = WebApplication.CreateBuilder(args);
}
catch (Exception exception)
{
    Log.Fatal(exception, "Startup failed at stage {Stage}", "Configuration loaded");
    await Log.CloseAndFlushAsync();
    return 1;
}

Log.Logger = SerilogSetup.CreateLogger(builder.Configuration);
builder.Services.AddSerilog(Log.Logger);

Log.Information(
    "Configuration loaded: environment {Environment}, files {ConfigurationFiles}",
    builder.Environment.EnvironmentName,
    ConfigurationFilesRead(builder)
);

// One flag takes the DbContext, the three health checks and the startup sequence together. The
// integration tier boots this same Program in-process once per test against no database at all, so
// without it every test in the suite would try to migrate Postgres.
var databaseEnabled = builder.Configuration.GetValue("Database:Enabled", true);

builder.Services.AddObservability(builder.Configuration);

if (databaseEnabled)
{
    builder.Services.AddPersistence(builder.Configuration);
}

// Registered here as well as inside AddPersistence, because with no database there is no other
// caller and MapHealthChecks below still needs the service. Calling it twice is a no-op.
builder.Services.AddHealthChecks();
builder.Services.AddOpenApi();

var app = builder.Build();

// Before StartAsync, so a schema that will not migrate is a container that never accepted a request
// rather than one serving errors from a half-built database.
if (databaseEnabled && !await DatabaseStartup.TryRunAsync(app.Services, CancellationToken.None))
{
    await Log.CloseAndFlushAsync();
    return 1;
}

app.UseSerilogRequestLogging(SerilogSetup.RequestLogging);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapHealthChecks(
    "/health",
    new HealthCheckOptions { ResponseWriter = HealthResponseWriter.WriteAsync }
);

// Liveness only, so no check may take part: a database outage must not make the process itself
// look dead. Readiness is /health's job, and conflating the two gets a healthy process killed
// for a downstream fault.
app.MapHealthChecks(
    "/alive",
    new HealthCheckOptions
    {
        Predicate = _ => false,
        ResponseWriter = HealthResponseWriter.WriteAsync,
    }
);

// Split rather than app.Run(): the bound URLs are only known once the server is listening, and
// Listening is the stage that tells a reader boot finished rather than stalled. Wrapped because a
// bound port fails here, and docs/ops-runbook.md's symptom table sends that reader to the last
// startup line - which has to name this stage rather than be an unformatted stack.
try
{
    await app.StartAsync();
}
catch (Exception exception)
{
    Log.Fatal(exception, "Startup failed at stage {Stage}", "Listening");
    await Log.CloseAndFlushAsync();
    return 1;
}

Log.Information("Listening: {Urls}", app.Urls.ToArray());

await app.WaitForShutdownAsync();
await Log.CloseAndFlushAsync();

return 0;

// Only the files that are actually on disk. A JSON source is registered whether or not its file
// exists - CreateBuilder adds two named after the assembly that this project has never had - and
// naming a source that was never read sends the reader hunting for a file that does not exist. The
// question this stage answers is "did it pick up appsettings.Development.json", so it lists what was
// read rather than what was offered.
static string[] ConfigurationFilesRead(WebApplicationBuilder builder)
{
    var contentRoot = builder.Environment.ContentRootPath;

    return builder
        .Configuration.Sources.OfType<JsonConfigurationSource>()
        .Where(source => source.Path is not null)
        .Where(source =>
            source.FileProvider is { } provider
                ? provider.GetFileInfo(source.Path!).Exists
                : File.Exists(Path.Combine(contentRoot, source.Path!))
        )
        .Select(source => source.Path!)
        .ToArray();
}
