// Minimal API endpoint group. One file per feature, registered from Program.cs.
//
// XML doc comments here are deliberate and are the exception to the minimal-comments
// rule: they feed the generated OpenAPI description that Scalar renders. Do NOT add
// them to private helpers, where they cost tokens and produce nothing.
//
// Three things make that true, and missing any of them publishes nothing while the API
// keeps working perfectly. Handlers are `internal`, not `private` — the generator walks
// the semantic model and cannot reach a private method. GenerateDocumentationFile is set
// in both WebApi.csproj and Application.csproj. And ONE line goes in <summary>, which is
// the operation's label; everything else goes in <remarks>, which is its description.
// No <para> — it leaks indentation and strips <c>; separate paragraphs with a blank ///.
//
// Prose in a /// is read by API consumers, so maintainer rationale belongs in a // beside
// it. -> docs/coding-standards.md § XML doc comments are published.
//
// No ILogger in this file, on purpose. The per-request outcome line comes from
// UseSerilogRequestLogging() in Program.cs; business outcomes are logged one layer down,
// in the service. An ILogger in a handler is a finding, not an improvement.
//
// No validation and no try/catch either. The service validates its own input and throws;
// the exception handler maps ValidationException to 400, NotFoundException to 404 and
// DomainException to 409, and stamps the TraceId while doing it.
//
// This shape now exists for real in src/TicketManager.WebApi/Issues/IssueEndpoints.cs, which
// is the authority when the two disagree. Every handler below now has a counterpart there,
// SearchAsync included; the real one binds [AsParameters] IssueQuery exactly as shown.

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
    internal static async Task<Ok<PagedResponse<IssueSummary>>> SearchAsync(
        [AsParameters] IssueQuery query,
        IssueService service,
        CancellationToken ct)
    {
        var page = await service.SearchAsync(query, ct);
        return TypedResults.Ok(page);
    }

    /// <summary>Creates an issue. The reporter is the authenticated caller.</summary>
    internal static async Task<Created<IssueResponse>> CreateAsync(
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
    internal static async Task<Ok<IssueResponse>> TransitionAsync(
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
    internal static async Task<Ok<IssueResponse>> AssignAsync(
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
    internal static async Task<Ok<IssueResponse>> GetAsync(
        string key,
        IssueService service,
        CancellationToken ct)
        // Not Results<Ok, NotFound> over a nullable return. The service throws
        // NotFoundException, so a missing issue is a 404 whose detail names the key it looked
        // for — one code path and one message shape across every operation, rather than a bare
        // 404 here and a described one everywhere else.
        => TypedResults.Ok(await service.GetAsync(key, ct));

    /// <summary>Partially updates an issue.</summary>
    /// <remarks>
    /// The <summary> above is one line because it becomes the operation's label; everything
    /// else belongs here, which becomes its description. A blank /// line separates
    /// paragraphs — <para> would leak its indentation and strip the <c> tags below.
    ///
    /// An absent property is left untouched and an explicit <c>null</c> clears the field.
    /// <c>status</c> is absent from this contract on purpose: it moves only through the
    /// transition endpoint.
    /// </remarks>
    internal static async Task<Ok<IssueResponse>> UpdateAsync(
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
//
// They live in the APPLICATION layer, not here — TicketManager.Application.Issues, beside the
// service that consumes them, following Application/Auth/AuthContracts.cs. Shown in this file
// only because an endpoint is where you meet them. Declaring them in a WebApi namespace would
// put the service's own parameter type in a layer it cannot reference.
// Real file: src/TicketManager.Application/Issues/IssueContracts.cs
//
// Every property is nullable, including the required ones. That is not laxness: System.Text.Json
// enforces no non-nullable reference type, and it binds an omitted enum to ordinal zero — so
// `IssueType Type` would make a body with no type silently mean Epic. Nullable here plus a check
// in the service is what turns both into a 400 naming the field.
//
// What these records OMIT is as much of the contract as what they carry: no ReporterId or
// ActorId (read from the token), no Key, Id or CreatedAt (generated by the domain), and no
// Status on the update request — that one would route around the transition table entirely.
// -> CLAUDE.md rule 10.

// ParentKey only — no ParentId. The public API addresses issues by key throughout, and
// offering both lets a caller send a mismatched pair and a handler pick the wrong one.
public sealed record CreateIssueRequest(
    string? ProjectKey,
    IssueType? Type,
    string? Title,
    string? Description,
    IssuePriority? Priority,
    string? ParentKey);

// Patched<T> carries whether the property was present at all, which a plain nullable cannot:
// absent means "leave it", present-and-null means "clear it". Application/Common/Patched.cs.
public sealed record UpdateIssueRequest(
    Patched<string?> Title,
    Patched<string?> Description,
    Patched<IssuePriority?> Priority,
    Patched<int?> StoryPoints);

public sealed record TransitionRequest(IssueStatus? ToStatus);

public sealed record AssignRequest(Guid? AssigneeId);
