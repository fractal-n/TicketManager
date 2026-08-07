using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration.Json;
using Scalar.AspNetCore;
using Serilog;
using TicketManager.Application.Auth;
using TicketManager.Infrastructure;
using TicketManager.Infrastructure.Observability;
using TicketManager.Infrastructure.Persistence;
using TicketManager.WebApi.Auth;
using TicketManager.WebApi.Boards;
using TicketManager.WebApi.Common;
using TicketManager.WebApi.Health;
using TicketManager.WebApi.Issues;
using TicketManager.WebApi.Users;
using Trace = System.Diagnostics.Activity;

// Not redundant with CreateLogger below: a malformed appsettings.json throws inside CreateBuilder,
// before IConfiguration exists, and this is what gives that window a structured line.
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

// Lets the integration tier boot this same Program in-process against no database at all.
var databaseEnabled = builder.Configuration.GetValue("Database:Enabled", true);

builder.Services.AddObservability(builder.Configuration);

builder.Services.AddAuth(builder.Configuration);
builder.Services.AddApplicationServices();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    // Does NOT validate: (IssueType)99 still binds, IssueService checks Enum.IsDefined. -> docs/coding-standards.md § Security.
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());

    options.SerializerOptions.Converters.Add(new PatchedJsonConverterFactory());
});

builder.Services.AddExceptionHandler<ApiExceptionHandler>();

if (databaseEnabled)
{
    builder.Services.AddPersistence(builder.Configuration);
}

// Also registered inside AddPersistence; calling it twice is a no-op. Needed here because with no
// database that call never runs and MapHealthChecks below still resolves the service.
builder.Services.AddHealthChecks();

// internal (not private) handlers + GenerateDocumentationFile in both projects, or the document
// publishes bare paths with no prose. Guarded by OpenApiDocumentTests. -> docs/coding-standards.md § XML doc comments.
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddSchemaTransformer<PatchedSchemaTransformer>();
    options.AddOperationTransformer<QueryParameterCasingTransformer>();
});

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] =
            // TraceId, not Id: Id is the full traceparent while Serilog's @tr is the bare 32-hex
            // trace id - Id would give every error a correlation value that finds nothing in the log.
            Trace.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier
);

var app = builder.Build();

// Before StartAsync: a schema that fails to migrate never accepts a request, rather than serve errors from a half-built database.
if (databaseEnabled && !await DatabaseStartup.TryRunAsync(app.Services, CancellationToken.None))
{
    await Log.CloseAndFlushAsync();
    return 1;
}

var devToken =
    app.Environment.IsDevelopment() && databaseEnabled
        ? await MintDevTokenAsync(app.Services)
        : null;

app.UseSerilogRequestLogging(SerilogSetup.RequestLogging);

// Outermost of the three: must precede UseStatusCodePages, which fills in a body for a bare status
// code - an exception reaching it unhandled would already be a written 500.
app.UseExceptionHandler();

// UseStatusCodePages is what gives a 401 a ProblemDetails body instead of an empty response.
app.UseStatusCodePages();

// Above an EXPLICIT UseRouting, and that is the whole point. WebApplication inserts UseRouting at
// the head of the pipeline unless it is called here, and StaticFileMiddleware skips any request that
// already matched an endpoint - so with the implicit ordering the catch-all below has matched every
// asset first and this line serves nothing. Silently: each asset answers 200 carrying index.html.
// -> scripts/_probe.ps1, Test-SpaAssets.
//
// It is also what makes the bundle anonymous, by position rather than by .AllowAnonymous(): serving
// here short-circuits before UseAuthorization ever sees the request. -> docs/architecture.md, Auth.
app.UseStaticFiles();
app.UseRouting();

// Ordering is not negotiable: authentication establishes identity, authorization decides access.
app.UseAuthentication();
app.UseAuthorization();

var authEndpoints = app.MapAuthEndpoints();

if (app.Environment.IsDevelopment())
{
    authEndpoints.MapDevTokenEndpoint();

    // AllowAnonymous on both: AddAuth's fallback policy covers every endpoint, so without these the API browser itself answers 401.
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference(options =>
        {
            options.AddPreferredSecuritySchemes(BearerSecuritySchemeTransformer.SchemeName);

            if (devToken is not null)
            {
                options.AddHttpAuthentication(
                    BearerSecuritySchemeTransformer.SchemeName,
                    scheme => scheme.Token = devToken.AccessToken
                );
            }
        })
        .AllowAnonymous();
}

app.MapUserEndpoints();
app.MapIssueEndpoints();
app.MapBoardEndpoints();

app.MapHealthChecks(
        "/health",
        new HealthCheckOptions { ResponseWriter = HealthResponseWriter.WriteAsync }
    )
    .AllowAnonymous();

// Liveness only: no check participates, so a database outage must not mark this process itself dead.
app.MapHealthChecks(
        "/alive",
        new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }
    )
    .AllowAnonymous();

// Without this, an unmatched route 401s (AddAuth's fallback policy), not 404s - misleading
// docs/ops-runbook.md's "401 on every request" row. Scoped to /api because the SPA row below now
// answers everything else: unscoped, an API typo would serve index.html with 200 and
// scripts/verify.ps1's /api/v1/no-such-route probe would pass against a broken API. Both rows sit at
// int.MaxValue, so the literal segment is what wins here rather than declaration order.
app.MapFallback("/api/{*path}", () => Results.NotFound()).AllowAnonymous();

// Client-side routing: /board and /issues/TM-7 belong to the SPA, and a refresh on one has to
// survive. {*path} explicitly rather than the one-argument overload, whose {*path:nonfile} default
// would leave a dotted path like /thing.json matching nothing and 401ing again.
//
// With no wwwroot on disk - every integration test - the file lookup finds nothing and this
// terminates 404, which is exactly what the single fallback it replaced did.
app.MapFallbackToFile("{*path}", "index.html").AllowAnonymous();

// StartAsync rather than app.Run(): the bound URLs are only known once listening, and the Listening
// line below is what tells a reader boot finished rather than stalled.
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

// The only place a token may be logged: inside IsDevelopment(), signed with the committed
// local-only key, for a seeded fake user. Strip this line from any excerpt copied into an artifact.
if (devToken is not null)
{
    Log.Information(
        "Listening: {Urls}, dev token {DevToken}",
        app.Urls.ToArray(),
        devToken.AccessToken
    );
}
else
{
    Log.Information("Listening: {Urls}", app.Urls.ToArray());
}

await app.WaitForShutdownAsync();
await Log.CloseAndFlushAsync();

return 0;

static async Task<AuthResponse?> MintDevTokenAsync(IServiceProvider services)
{
    await using var scope = services.CreateAsyncScope();

    return await scope
        .ServiceProvider.GetRequiredService<AuthService>()
        .IssueDevTokenAsync(SeedUsers.AdminEmail, CancellationToken.None);
}

// Filters to files actually on disk. A JSON source is registered whether or not its file exists, and
// naming one that was never read sends the reader hunting for a file that is not there.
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
