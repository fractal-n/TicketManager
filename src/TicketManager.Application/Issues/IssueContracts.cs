using TicketManager.Application.Common;
using TicketManager.Domain.Issues;

namespace TicketManager.Application.Issues;

// Every request property below is nullable, including required ones: System.Text.Json enforces no
// non-nullable reference types and binds an omitted enum to ordinal zero, so a non-nullable property
// would silently accept a missing field as its default. What's absent is deliberate too - no
// ReporterId/ActorId/Key/Id/CreatedAt/Status. -> CLAUDE.md rule 10, docs/coding-standards.md § Security.

/// <summary>A new issue. The reporter is the authenticated caller, never a field here.</summary>
/// <param name="ProjectKey">The project to raise it in, by key — <c>TM</c>. Required.</param>
/// <param name="Type">Required. Determines what may be its parent.</param>
/// <param name="Title">Required. Trimmed, and 256 characters at most.</param>
/// <param name="Description">Optional free text, unbounded. Omitted from list and board responses.</param>
/// <param name="Priority">Optional; defaults to <c>Medium</c>.</param>
/// <param name="ParentKey">
/// Optional parent, by key. The hierarchy rule <c>Epic → Story → (Task | Bug)</c> is enforced, so a
/// parent of the wrong type is a <c>409</c>.
/// </param>
public sealed record CreateIssueRequest(
    string? ProjectKey,
    IssueType? Type,
    string? Title,
    string? Description,
    IssuePriority? Priority,
    string? ParentKey
);

/// <summary>A partial edit. Send only the fields you are changing.</summary>
/// <remarks>
/// An absent property leaves its field untouched; a property sent as <c>null</c> clears it. Nothing
/// here is required.
///
/// <c>Title</c> and <c>Priority</c> cannot be cleared, so an explicit null for either is a
/// <c>400</c>. <c>Status</c> is absent on purpose: it moves only through the transition endpoint.
/// </remarks>
public sealed record UpdateIssueRequest(
    Patched<string?> Title,
    Patched<string?> Description,
    Patched<IssuePriority?> Priority,
    Patched<int?> StoryPoints
);

/// <summary>A requested status move. Rejected with <c>409</c> if the workflow forbids it.</summary>
public sealed record TransitionRequest(IssueStatus? ToStatus);

/// <summary>An assignment. A null <c>AssigneeId</c> unassigns, and is legal.</summary>
public sealed record AssignRequest(Guid? AssigneeId);

/// <summary>How a search orders its results. <c>Newest</c> when the caller sends no <c>sort</c>.</summary>
public enum IssueSort
{
    Newest,
    Oldest,
    Priority,
}

// Enums stay typed rather than string?, so Scalar renders their member names. Query binding goes
// through Enum.TryParse, which like the body path accepts numbers - so ?status=99 binds to an
// undefined member and IssueService rejects it with Enum.IsDefined.
// The /// block below is formatting-sensitive. -> docs/coding-standards.md § XML doc comments

/// <summary>The search filters. Absent means "do not filter on this".</summary>
/// <param name="Q">Free text, matched case-insensitively against the title and the key.</param>
/// <param name="Type">Exact match on issue type.</param>
/// <param name="Status">Exact match on status. Use the board endpoint for all five at once.</param>
/// <param name="AssigneeId">
/// A user id, or the literal <c>unassigned</c> to return only issues with no assignee. A single
/// parameter rather than an id plus a boolean, so there is no combination of the two to define.
/// </param>
/// <param name="EpicId">
/// An epic's id. Matches the whole subtree beneath it — the epic's stories and the tasks and bugs
/// beneath those — because a board filtered to direct children only would drop every task.
/// </param>
/// <param name="Priority">Exact match on priority.</param>
/// <param name="Sort">
/// Defaults to <c>Newest</c>. <c>Priority</c> orders <c>Critical</c> before <c>High</c>
/// before <c>Medium</c> before <c>Low</c>, not alphabetically.
/// </param>
/// <param name="Page">1-based. Defaults to 1; anything below 1 is a <c>400</c>.</param>
/// <param name="PageSize">Defaults to 25, maximum 100. Outside that range is a <c>400</c>.</param>
/// <remarks>
/// An enum filter takes the member name exactly and is case-sensitive, so <c>?status=todo</c> is a
/// <c>400</c> where <c>?status=Todo</c> is not. No typed parameter binds an empty value either, so
/// omit a filter you are not applying rather than sending <c>?status=</c>.
///
/// No <c>label</c>: labels are specified and deliberately unimplemented. An unknown query parameter
/// is discarded silently, so sending one returns unfiltered results rather than an error.
/// </remarks>
public sealed record IssueQuery(
    string? Q,
    IssueType? Type,
    IssueStatus? Status,
    string? AssigneeId,
    Guid? EpicId,
    IssuePriority? Priority,
    IssueSort? Sort,
    int? Page,
    int? PageSize
)
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;

    /// <summary>The value of <c>assigneeId</c> that selects issues with no assignee.</summary>
    public const string Unassigned = "unassigned";
}

// Plain comments here, not ///: this record crosses no HTTP boundary, so nothing publishes. Every
// optional value from IssueQuery is already resolved, so the repository can't disagree with the
// boundary about a default. UnassignedOnly is separate from AssigneeId because they are three states -
// no filter, a named assignee, or explicitly nobody - which a nullable id alone can't express.
public sealed record IssueFilter(
    string? Text,
    IssueType? Type,
    IssueStatus? Status,
    Guid? AssigneeId,
    bool UnassignedOnly,
    Guid? EpicId,
    IssuePriority? Priority,
    IssueSort Sort,
    int Page,
    int PageSize
);

// Narrower than IssueResponse: Description maps to unbounded text, and a page of 25 or a whole board
// would otherwise ship hundreds of descriptions nothing renders. See remarks for what a consumer sees.

/// <summary>An issue as a list row.</summary>
/// <remarks>
/// Narrower than the single-issue response: no <c>description</c>, <c>reporterId</c>, <c>parentId</c>
/// or timestamps. Fetch <c>GET /issues/{key}</c> when one row is opened.
/// </remarks>
public sealed record IssueSummary(
    Guid Id,
    string Key,
    IssueType Type,
    string Title,
    IssueStatus Status,
    IssuePriority Priority,
    int? StoryPoints,
    Guid? AssigneeId
)
{
    public static IssueSummary From(Issue issue) =>
        new(
            issue.Id,
            issue.Key,
            issue.Type,
            issue.Title,
            issue.Status,
            issue.Priority,
            issue.StoryPoints,
            issue.AssigneeId
        );
}

/// <summary>An issue as the API returns it.</summary>
public sealed record IssueResponse(
    Guid Id,
    string Key,
    IssueType Type,
    string Title,
    string? Description,
    IssueStatus Status,
    IssuePriority Priority,
    int? StoryPoints,
    Guid? AssigneeId,
    Guid ReporterId,
    Guid? ParentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
)
{
    public static IssueResponse From(Issue issue) =>
        new(
            issue.Id,
            issue.Key,
            issue.Type,
            issue.Title,
            issue.Description,
            issue.Status,
            issue.Priority,
            issue.StoryPoints,
            issue.AssigneeId,
            issue.ReporterId,
            issue.ParentId,
            issue.CreatedAt,
            issue.UpdatedAt
        );
}
