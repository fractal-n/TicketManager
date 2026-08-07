using Microsoft.AspNetCore.Diagnostics;
using TicketManager.Application;
using TicketManager.Domain;

namespace TicketManager.WebApi.Common;

// A // rather than a ///: this type reaches no published document. Translates the exceptions that
// are an answer rather than a fault - ValidationException and a binding failure to 400,
// NotFoundException to 404, DomainException to 409. Anything else stays unhandled and becomes a 500.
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
            // Without this arm, registering UseExceptionHandler turns every malformed body into a 500
            // instead of ASP.NET's own status. Guarded by
            // Transition_WithABodyThatCannotBind_Returns400NotAnUnhandled500.
            BadHttpRequestException badRequest => (badRequest.StatusCode, "Invalid request"),
            _ => (0, string.Empty),
        };

        if (status is 0)
        {
            return false;
        }

        // Warning, not Error: every case reaching here is an expected outcome. -> docs/coding-standards.md § Logging.
        logger.LogWarning(
            exception,
            "{Method} {Path} rejected with {StatusCode}",
            httpContext.Request.Method,
            httpContext.Request.Path,
            status
        );

        httpContext.Response.StatusCode = status;

        // Through IProblemDetailsService, not written here directly, so CustomizeProblemDetails in
        // Program.cs still stamps the traceId. -> docs/coding-standards.md § Errors and validation.
        return await problemDetails.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails =
                {
                    Status = status,
                    Title = title,
                    Detail = exception.Message,
                },
            }
        );
    }
}
