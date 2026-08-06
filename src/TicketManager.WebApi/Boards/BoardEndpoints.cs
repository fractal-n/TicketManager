using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Boards;

namespace TicketManager.WebApi.Boards;

// No ILogger, no validation, no try/catch, for the reasons IssueEndpoints.cs states: the per-request
// line comes from UseSerilogRequestLogging, BoardService validates its own input and throws, and
// ApiExceptionHandler maps ValidationException and NotFoundException while stamping the traceId.
//
// The handler is internal rather than private so the OpenAPI generator can reach it, and its /// is
// read by a consumer of the API. -> docs/coding-standards.md § Comments.
public static class BoardEndpoints
{
    public static RouteGroupBuilder MapBoardEndpoints(this IEndpointRouteBuilder app)
    {
        // RequireAuthorization is redundant against the fallback policy in AddAuth and is kept as
        // documentation: reading this file alone should say whether the group is protected.
        var group = app.MapGroup("/api/v1/boards").WithTags("Boards").RequireAuthorization();

        group.MapGet("{projectKey}", GetAsync);

        return group;
    }

    /// <summary>Returns a project's board.</summary>
    /// <remarks>
    /// One column per status in workflow order — <c>Backlog</c>, <c>Todo</c>, <c>InProgress</c>,
    /// <c>InReview</c>, <c>Done</c> — with every column present even when empty, because the columns
    /// are built from the status list rather than by grouping whatever rows came back. Cards within a
    /// column are ordered oldest first.
    ///
    /// Not a paged envelope, and it takes no filters: the filter set lives on
    /// <c>GET /api/v1/issues</c>. Cards omit <c>description</c>, so render a board from these and
    /// fetch the issue when one is opened.
    ///
    /// There is no ordering field within a column, so moving a card between columns is a plain call to
    /// <c>POST /issues/{key}/transition</c> and moving one within a column is not a thing this API
    /// models.
    /// </remarks>
    internal static async Task<Ok<BoardResponse>> GetAsync(
        string projectKey,
        BoardService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.GetAsync(projectKey, ct));
}
