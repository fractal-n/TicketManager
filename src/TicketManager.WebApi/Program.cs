using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using TicketManager.WebApi.Health;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddOpenApi();

var app = builder.Build();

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

app.Run();
