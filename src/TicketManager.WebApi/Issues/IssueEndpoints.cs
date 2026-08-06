using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TicketManager.Application.Activities;
using TicketManager.Application.Common;
using TicketManager.Application.Issues;
using TicketManager.WebApi.Auth;

namespace TicketManager.WebApi.Issues;

// No ILogger in this file, on purpose. The per-request outcome line comes from
// UseSerilogRequestLogging in Program.cs and business outcomes are logged in IssueService; an ILogger
// in a handler would double the line on every request that logs both.
//
// No validation here either, and no try/catch. IssueService validates its own input and throws
// ValidationException, and the domain throws DomainException - ApiExceptionHandler maps both, along
// with NotFoundException, and stamps the traceId while doing it.
public static class IssueEndpoints
{
    public static RouteGroupBuilder MapIssueEndpoints(this IEndpointRouteBuilder app)
    {
        // RequireAuthorization is redundant against the fallback policy in AddAuth and is kept as
        // documentation: reading this file alone should say whether the group is protected.
        var group = app.MapGroup("/api/v1/issues").WithTags("Issues").RequireAuthorization();

        group.MapGet("", SearchAsync);
        group.MapPost("", CreateAsync);
        group.MapGet("{key}", GetAsync);
        group.MapPatch("{key}", UpdateAsync);
        group.MapPost("{key}/transition", TransitionAsync);
        group.MapPost("{key}/assign", AssignAsync);
        group.MapGet("{key}/activity", ListActivityAsync);

        return group;
    }

    /// <summary>
    /// Searches issues. Every filter is optional and an absent one does not filter; results carry the
    /// page, the page size, and the total the filter matched before paging.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>assigneeId</c> takes a user id or the literal <c>unassigned</c>. <c>epicId</c> matches the
    /// whole subtree beneath an epic, not only its direct children. There is no <c>label</c> filter
    /// yet — labels are specified and deliberately unimplemented, and an unknown query parameter is
    /// discarded rather than refused, so sending one returns unfiltered results.
    /// </para>
    /// <para>
    /// <b>Send an enum filter as the member name listed here, and omit a filter you are not applying
    /// rather than sending it empty.</b> Query-string binding is case-sensitive, so <c>status=todo</c>
    /// is a <c>400</c> where <c>status=Todo</c> is not, and no typed parameter can bind an empty value
    /// — <c>?status=</c>, <c>?page=</c> and <c>?epicId=</c> are all refused.
    /// </para>
    /// </remarks>
    private static async Task<Ok<PagedResponse<IssueSummary>>> SearchAsync(
        [AsParameters] IssueQuery query,
        IssueService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.SearchAsync(query, ct));

    /// <summary>Creates an issue. The reporter is the authenticated caller.</summary>
    private static async Task<Created<IssueResponse>> CreateAsync(
        CreateIssueRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    )
    {
        // The actor comes from the principal, never from the request body. CreateIssueRequest carries
        // no reporter field at all, so there is nothing here to prefer over the token.
        var issue = await service.CreateAsync(request, principal.UserId(), ct);

        return TypedResults.Created($"/api/v1/issues/{issue.Key}", issue);
    }

    /// <summary>Returns a single issue by key.</summary>
    private static async Task<Ok<IssueResponse>> GetAsync(
        string key,
        IssueService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.GetAsync(key, ct));

    /// <summary>
    /// Partially updates an issue. An absent property is left untouched; an explicit null clears a
    /// clearable field. Status is not updatable here - it moves only through the transition endpoint.
    /// </summary>
    private static async Task<Ok<IssueResponse>> UpdateAsync(
        string key,
        UpdateIssueRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    ) => TypedResults.Ok(await service.UpdateAsync(key, request, principal.UserId(), ct));

    /// <summary>Moves an issue to a new status. Rejects transitions the workflow forbids.</summary>
    private static async Task<Ok<IssueResponse>> TransitionAsync(
        string key,
        TransitionRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    ) => TypedResults.Ok(await service.TransitionAsync(key, request, principal.UserId(), ct));

    /// <summary>Assigns or unassigns an issue. A null assigneeId unassigns.</summary>
    private static async Task<Ok<IssueResponse>> AssignAsync(
        string key,
        AssignRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    ) => TypedResults.Ok(await service.AssignAsync(key, request, principal.UserId(), ct));

    /// <summary>One issue's history, oldest first. Append-only, so there is no write here.</summary>
    private static async Task<Ok<PagedResponse<ActivityResponse>>> ListActivityAsync(
        string key,
        IssueService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.ListActivityAsync(key, ct));
}
