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
//
// The handlers are internal rather than private because the OpenAPI generator walks the semantic
// model and cannot reach a private method: with private handlers the document publishes schema prose
// and no operation prose, which looks complete and is not. Every /// below is read by a consumer of
// the API, so maintainer rationale goes in a // comment instead.
// -> docs/coding-standards.md § Comments.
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

    /// <summary>Searches issues, with filtering, sorting and paging.</summary>
    /// <remarks>
    /// Every filter is optional and an absent one does not filter. The response carries the page, the
    /// page size, and <c>totalCount</c> — the total the filter matched before paging, not the number
    /// of rows on this page.
    ///
    /// Send an enum filter as the member name listed here, and omit a filter you are not applying
    /// rather than sending it empty. Enum values are case-sensitive, so <c>status=todo</c> is a
    /// <c>400</c> where <c>status=Todo</c> is not, and no typed parameter binds an empty value —
    /// <c>?status=</c>, <c>?page=</c> and <c>?epicId=</c> are all refused. Parameter names themselves
    /// are matched case-insensitively.
    ///
    /// There is no <c>label</c> filter yet. Labels are specified and deliberately unimplemented, and
    /// an unknown query parameter is discarded rather than refused, so sending one returns unfiltered
    /// results instead of an error.
    /// </remarks>
    internal static async Task<Ok<PagedResponse<IssueSummary>>> SearchAsync(
        [AsParameters] IssueQuery query,
        IssueService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.SearchAsync(query, ct));

    /// <summary>Creates an issue. The reporter is the authenticated caller.</summary>
    /// <remarks>
    /// The key is generated as <c>{projectKey}-{n}</c> and cannot be supplied; the new issue starts in
    /// <c>Backlog</c> and is unassigned. <c>Location</c> on the <c>201</c> carries its URL.
    ///
    /// <c>parentKey</c> is optional and the hierarchy <c>Epic → Story → (Task | Bug)</c> is enforced,
    /// so a parent of the wrong type is a <c>409</c>. An unknown <c>projectKey</c> or
    /// <c>parentKey</c> is a <c>404</c> naming the one that was not found.
    /// </remarks>
    internal static async Task<Created<IssueResponse>> CreateAsync(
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
    /// <remarks>
    /// The key is the human-readable one — <c>TM-14</c>, not the <c>id</c>. A key that matches nothing
    /// is a <c>404</c> whose <c>detail</c> names the key it looked for.
    /// </remarks>
    internal static async Task<Ok<IssueResponse>> GetAsync(
        string key,
        IssueService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.GetAsync(key, ct));

    /// <summary>Partially updates an issue.</summary>
    /// <remarks>
    /// An absent property is left untouched and an explicit <c>null</c> clears the field, which is a
    /// real distinction rather than two spellings of the same thing. <c>description</c> and
    /// <c>storyPoints</c> can be cleared; <c>title</c> and <c>priority</c> cannot, so an explicit
    /// <c>null</c> for either is a <c>400</c>.
    ///
    /// <c>status</c> is absent from this contract on purpose — it moves only through
    /// <c>POST /issues/{key}/transition</c>, so that no edit can route around the transition table.
    /// Sending it anyway changes nothing and is not an error.
    ///
    /// Each field that actually changes writes one history entry. A body that repeats the current
    /// values is accepted, writes nothing, and leaves <c>updatedAt</c> where it was.
    /// </remarks>
    internal static async Task<Ok<IssueResponse>> UpdateAsync(
        string key,
        UpdateIssueRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    ) => TypedResults.Ok(await service.UpdateAsync(key, request, principal.UserId(), ct));

    /// <summary>Moves an issue to a new status.</summary>
    /// <remarks>
    /// Only these moves are legal, and anything else is a <c>409</c> whose <c>detail</c> names both
    /// states:
    ///
    /// <c>Backlog → Todo</c>; <c>Todo → Backlog | InProgress</c>;
    /// <c>InProgress → Todo | InReview</c>; <c>InReview → InProgress | Done</c>;
    /// <c>Done → Todo</c>, which is how an issue is reopened.
    ///
    /// A status is never skipped, so <c>Backlog</c> to <c>Done</c> is four requests. Every accepted
    /// move writes a <c>Status</c> history entry attributed to the caller.
    /// </remarks>
    internal static async Task<Ok<IssueResponse>> TransitionAsync(
        string key,
        TransitionRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    ) => TypedResults.Ok(await service.TransitionAsync(key, request, principal.UserId(), ct));

    /// <summary>Assigns or unassigns an issue.</summary>
    /// <remarks>
    /// A null <c>assigneeId</c> unassigns, and is a legal request rather than a missing field. An
    /// <c>assigneeId</c> that matches no user is a <c>404</c>, checked before the write so it cannot
    /// surface as a foreign-key failure.
    ///
    /// Any authenticated caller may assign any issue to anyone; there is no ownership check. A change
    /// writes an <c>AssigneeId</c> history entry attributed to the caller, and re-sending the current
    /// assignee writes nothing.
    /// </remarks>
    internal static async Task<Ok<IssueResponse>> AssignAsync(
        string key,
        AssignRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct
    ) => TypedResults.Ok(await service.AssignAsync(key, request, principal.UserId(), ct));

    /// <summary>Returns one issue's history, oldest first.</summary>
    /// <remarks>
    /// Append-only: there is no endpoint that edits or deletes an entry. Creation, every changed
    /// field, every transition and every assignment appear here, each carrying the <c>actorId</c> read
    /// from the caller's token rather than from any request body — which is what makes the trail worth
    /// reading.
    ///
    /// Enveloped like every list response but not actually paged, so <c>page</c> is always <c>1</c>
    /// and <c>totalCount</c> equals the number of items returned.
    /// </remarks>
    internal static async Task<Ok<PagedResponse<ActivityResponse>>> ListActivityAsync(
        string key,
        IssueService service,
        CancellationToken ct
    ) => TypedResults.Ok(await service.ListActivityAsync(key, ct));
}
