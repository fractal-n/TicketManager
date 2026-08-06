using Microsoft.AspNetCore.Diagnostics;
using TicketManager.Application;
using TicketManager.Domain;

namespace TicketManager.WebApi.Common;

/// <summary>
/// Translates the exceptions that represent an answer rather than a fault into RFC 9457
/// <c>ProblemDetails</c>: <c>ValidationException</c> and a binding failure to <c>400</c>,
/// <c>NotFoundException</c> to <c>404</c>, <c>DomainException</c> to <c>409</c>. Anything else stays
/// unhandled and becomes a <c>500</c>.
/// </summary>
internal sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<ApiExceptionHandler> logger
) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken
    )
    {
        var (status, title) = exception switch
        {
            ValidationException => (StatusCodes.Status400BadRequest, "Invalid request"),
            NotFoundException => (StatusCodes.Status404NotFound, "Not found"),
            DomainException => (StatusCodes.Status409Conflict, "Conflict"),
            // Model binding failed before any application code ran: an enum name that is not a
            // member, a string where a number belongs, a truncated body. IssueService's Enum.IsDefined
            // guard cannot reach these - System.Text.Json throws while materialising the parameter.
            //
            // This arm exists because registering UseExceptionHandler *regressed* the framework's own
            // behaviour. BadHttpRequestException already carries the right status, and ASP.NET honours
            // it when nothing intercepts the exception - but with a handler in the pipeline, declining
            // it here leaves it unhandled and the response becomes a 500 for a request the framework
            // had already classified as a 400. Found by scripts/verify.ps1, invisible to every test,
            // because they all send well-formed bodies.
            //
            // Its own StatusCode rather than a literal 400, so a payload-too-large stays a 413.
            BadHttpRequestException badRequest => (badRequest.StatusCode, "Invalid request"),
            // Zero rather than 500: falling through to `return false` below leaves the exception
            // unhandled, which is what produces the 500 *and* the logged stack. Writing a tidy
            // ProblemDetails for an unrecognised exception would turn every genuine defect into a
            // handled-looking response.
            _ => (0, string.Empty),
        };

        if (status is 0)
        {
            return false;
        }

        // Logged exactly once, here, because this is the layer that handles it. The services throw and
        // deliberately do not catch - a log-and-rethrow would print the same stack twice and hide
        // which layer owned the failure. Warning rather than Error: every case reaching this point is
        // an expected outcome of a request, not a fault. The stack still earns its place, because for a
        // 400 it names which guard rejected the input, or which property failed to bind.
        logger.LogWarning(
            exception,
            "{Method} {Path} rejected with {StatusCode}",
            httpContext.Request.Method,
            httpContext.Request.Path,
            status
        );

        httpContext.Response.StatusCode = status;

        // Through IProblemDetailsService, never by serialising the body here. That service is what runs
        // CustomizeProblemDetails in Program.cs, which stamps the traceId every error response carries
        // - the whole of docs/ops-runbook.md's step 3 to 4 depends on it. Writing the JSON directly
        // produces a body that looks correct and silently breaks the diagnostic loop, which is also
        // why TypedResults.Problem is not used for the 400s.
        return await problemDetails.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails =
                {
                    Status = status,
                    Title = title,
                    // For the three application exceptions the message is ours and names the values
                    // involved - "Cannot transition from Backlog to Done". That specificity is the
                    // point: it makes a 409 diagnosable without reading the log.
                    //
                    // A binding failure's message is the framework's instead, and mentions the request
                    // type it could not materialise. Passed through rather than replaced: the type
                    // names are already published in the OpenAPI document, and the JSON path that
                    // actually failed is in the inner exception, which the log line above carries.
                    Detail = exception.Message,
                },
            }
        );
    }
}
