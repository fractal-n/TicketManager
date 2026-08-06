using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Boards;

namespace TicketManager.WebApi.Boards;

// No ILogger, no validation, no try/catch, for the reasons IssueEndpoints.cs states: the per-request
// line comes from UseSerilogRequestLogging, BoardService validates its own input and throws, and
// ApiExceptionHandler maps ValidationException and NotFoundException while stamping the traceId.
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

    /// <summary>
    /// A project's board: one column per status in workflow order, every column present even when
    /// empty, each ordered by creation date.
    /// </summary>
    /// <remarks>
    /// Takes no filters, deliberately — the filter set lives on <c>GET /api/v1/issues</c>. There is
    /// also no ordering within a column and no rank field, so a cross-column drag is a plain status
    /// transition; see docs/architecture.md § Ordering.
    /// </remarks>
    private static async Task<Ok<BoardResponse>> GetAsync(
        string projectKey,
        BoardService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.GetAsync(projectKey, ct));
}
