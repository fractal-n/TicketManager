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
// System.Diagnostics.Activity, aliased to the role it plays here: Trace.Current reads as tracing at the
// use site below, and it leaves the name free for TicketManager.Domain.Activities.Activity, the
// audit-trail entity. The two do not in fact meet in this file - composing endpoints never builds a
// history entry - but they do in Application/Issues/IssueService.cs, which aliases Stopwatch for the
// mirror-image reason.
using Trace = System.Diagnostics.Activity;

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

// Not inside the databaseEnabled branch: the integration tier runs with no database and still has to
// exercise [Authorize] against a real token.
builder.Services.AddAuth(builder.Configuration);
builder.Services.AddApplicationServices();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    // Enums as names, in both directions. Without this JsonSerializerDefaults.Web - which supplies
    // camelCase and case-insensitive matching but not this - would reject {"toStatus":"InProgress"}
    // with a 400 and serialise a status back as 2. It also makes the OpenAPI document Scalar renders
    // list the member names rather than integers.
    //
    // It does NOT validate: the converter still accepts numbers, so (IssueType)99 binds happily and
    // IssueService checks Enum.IsDefined. -> docs/coding-standards.md § Security.
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());

    // Registered rather than attached to Patched<T> with [JsonConverter], so the Application layer
    // holds no serialisation concern. One registration covers every Patched<T> that will ever exist.
    options.SerializerOptions.Converters.Add(new PatchedJsonConverterFactory());
});

// Maps ValidationException to 400, NotFoundException to 404 and DomainException to 409, each as
// ProblemDetails carrying the traceId. Anything else it declines, which leaves the 500 and its stack
// intact.
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

if (databaseEnabled)
{
    builder.Services.AddPersistence(builder.Configuration);
}

// Registered here as well as inside AddPersistence, because with no database there is no other
// caller and MapHealthChecks below still needs the service. Calling it twice is a no-op.
builder.Services.AddHealthChecks();

// The prose in this document comes from /// comments, which only reach it because
// GenerateDocumentationFile is set in WebApi.csproj and Application.csproj and the handlers are
// internal rather than private. Miss either and the page serves bare paths, silently - which is what
// the OpenApiDocumentTests exist to catch.
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddSchemaTransformer<PatchedSchemaTransformer>();
    options.AddOperationTransformer<QueryParameterCasingTransformer>();
});

// Turns a bare status code from the pipeline - the 401 an absent token produces - into RFC 9457
// ProblemDetails. The traceId is what makes docs/ops-runbook.md step 3 to 4 work at all.
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] =
            // TraceId, not Id. Id is the full traceparent (00-<trace>-<span>-01) while Serilog's @tr
            // is the bare 32-hex trace id, so returning Id would give every error response a
            // correlation value that finds nothing in the log - a diagnostic loop that looks wired
            // and silently is not.
            Trace.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier
);

var app = builder.Build();

// Before StartAsync, so a schema that will not migrate is a container that never accepted a request
// rather than one serving errors from a half-built database.
if (databaseEnabled && !await DatabaseStartup.TryRunAsync(app.Services, CancellationToken.None))
{
    await Log.CloseAndFlushAsync();
    return 1;
}

// Minted here because it needs the seeded users, and printed on the Listening line below. Two
// consumers, one token: Scalar's pre-populated field and a pasteable line in the log.
var devToken =
    app.Environment.IsDevelopment() && databaseEnabled
        ? await MintDevTokenAsync(app.Services)
        : null;

app.UseSerilogRequestLogging(SerilogSetup.RequestLogging);

// Outermost of the three, so a thrown exception is translated before anything else sees the response.
// It has to precede UseStatusCodePages: that one fills in a body for a bare status code, and an
// exception that reached it unhandled would already have been written as a 500.
app.UseExceptionHandler();

// Ordering is not negotiable: authentication establishes who the caller is, authorization decides
// whether they may proceed, and UseStatusCodePages is what gives the 401 a ProblemDetails body
// instead of an empty response.
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

var authEndpoints = app.MapAuthEndpoints();

if (app.Environment.IsDevelopment())
{
    // Registered here rather than behind a check inside the group, so outside Development the route
    // does not exist at all and there is no code path left to misconfigure.
    authEndpoints.MapDevTokenEndpoint();

    // AllowAnonymous on both: the fallback policy in AddAuth applies to every endpoint, so without
    // these the API browser itself answers 401 - which reads as a broken Scalar rather than a
    // working policy.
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
    )
    .AllowAnonymous();

// Without this an unknown URL answers 401, not 404: the fallback policy in AddAuth applies to
// requests that match no endpoint at all, not only to endpoints carrying no authorization metadata.
// That puts every typo'd path into docs/ops-runbook.md's "401 on every request -> expired or wrong
// token" row and sends the reader after a token problem that does not exist. The explicit {*path}
// pattern rather than MapFallback's default {*path:nonfile}, so a mistyped /thing.json lands here
// too; AllowAnonymous is what lets it answer at all.
app.MapFallback("{*path}", () => Results.NotFound()).AllowAnonymous();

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

// Two templates rather than one with a null: outside Development this line would otherwise carry a
// "DevToken": null field, advertising a token that environment will never mint. The boot log is the
// primary diagnostic surface here, and a field that is always empty is a field a reader stops
// trusting.
//
// The token branch is the one place a token may be logged, and only ever here: inside
// IsDevelopment(), signed with the committed local-only key, for a seeded fake user. It is what
// removes re-authentication from the loop entirely. Strip that line from any excerpt copied into an
// artifact.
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

// Through the same service the dev-token endpoint calls, so the token in the log and the token from
// scripts/token.ps1 cannot come from two different code paths that drift.
static async Task<AuthResponse?> MintDevTokenAsync(IServiceProvider services)
{
    await using var scope = services.CreateAsyncScope();

    return await scope
        .ServiceProvider.GetRequiredService<AuthService>()
        .IssueDevTokenAsync(SeedUsers.AdminEmail, CancellationToken.None);
}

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
