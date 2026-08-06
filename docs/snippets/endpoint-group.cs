// Minimal API endpoint group. One file per feature, registered from Program.cs.
//
// XML doc comments here are deliberate and are the exception to the minimal-comments
// rule: they feed the generated OpenAPI description that Scalar renders. Do NOT add
// them to private helpers, where they cost tokens and produce nothing.
//
// No ILogger in this file, on purpose. The per-request outcome line comes from
// UseSerilogRequestLogging() in Program.cs; business outcomes are logged one layer down,
// in the service. An ILogger in a handler is a finding, not an improvement.

namespace TicketManager.WebApi.Issues;

public static class IssueEndpoints
{
    public static RouteGroupBuilder MapIssueEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/issues")
            .WithTags("Issues")
            .RequireAuthorization();

        group.MapGet("", SearchAsync);
        group.MapPost("", CreateAsync);
        group.MapGet("{key}", GetAsync);
        group.MapPatch("{key}", UpdateAsync);
        group.MapPost("{key}/transition", TransitionAsync);
        group.MapPost("{key}/assign", AssignAsync);

        return group;
    }

    /// <summary>Searches issues with filtering, sorting and paging.</summary>
    private static async Task<Ok<PagedResponse<IssueSummary>>> SearchAsync(
        [AsParameters] IssueQuery query,
        IssueService service,
        CancellationToken ct)
    {
        var page = await service.SearchAsync(query, ct);
        return TypedResults.Ok(page);
    }

    /// <summary>Creates an issue. The reporter is the authenticated caller.</summary>
    private static async Task<Created<IssueResponse>> CreateAsync(
        CreateIssueRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        // The actor comes from the principal, never from the request body. Accept an
        // actor id from a client and any caller can forge the activity trail.
        var issue = await service.CreateAsync(request, principal.UserId(), ct);
        return TypedResults.Created($"/api/v1/issues/{issue.Key}", issue);
    }

    /// <summary>Moves an issue to a new status. Rejects transitions the workflow forbids.</summary>
    private static async Task<Ok<IssueResponse>> TransitionAsync(
        string key,
        TransitionRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        // DomainException from an illegal transition is translated to 409 by the
        // exception-handling middleware. Nothing to catch here.
        var issue = await service.TransitionAsync(key, request.ToStatus, principal.UserId(), ct);
        return TypedResults.Ok(issue);
    }

    /// <summary>Assigns or unassigns an issue. A null assigneeId unassigns.</summary>
    private static async Task<Ok<IssueResponse>> AssignAsync(
        string key,
        AssignRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var issue = await service.AssignAsync(key, request.AssigneeId, principal.UserId(), ct);
        return TypedResults.Ok(issue);
    }

    /// <summary>Returns a single issue by key.</summary>
    private static async Task<Results<Ok<IssueResponse>, NotFound>> GetAsync(
        string key,
        IssueService service,
        CancellationToken ct)
    {
        var issue = await service.GetAsync(key, ct);
        return issue is null ? TypedResults.NotFound() : TypedResults.Ok(issue);
    }

    /// <summary>
    /// Partially updates an issue. An absent property is left untouched; an explicit null
    /// clears a nullable field.
    /// </summary>
    private static async Task<Ok<IssueResponse>> UpdateAsync(
        string key,
        UpdateIssueRequest request,
        IssueService service,
        ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var issue = await service.UpdateAsync(key, request, principal.UserId(), ct);
        return TypedResults.Ok(issue);
    }
}

// ---------------------------------------------------------------------------
// Requests and responses: records, named by intent, never suffixed "Dto".
// A null property on a PATCH request means "clear it"; absent means "leave it".

// ParentKey only — no ParentId. The public API addresses issues by key throughout, and
// offering both lets a caller send a mismatched pair and a handler pick the wrong one.
public sealed record CreateIssueRequest(
    string ProjectKey,
    IssueType Type,
    string Title,
    string? Description,
    string? ParentKey);

public sealed record TransitionRequest(IssueStatus ToStatus);

public sealed record AssignRequest(Guid? AssigneeId);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
