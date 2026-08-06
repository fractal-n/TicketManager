using Microsoft.Extensions.Logging;
using TicketManager.Application.Activities;
using TicketManager.Application.Common;
using TicketManager.Application.Projects;
using TicketManager.Application.Users;
using TicketManager.Domain.Activities;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;
// Aliased rather than `using System.Diagnostics`, because that namespace also holds an Activity and
// importing it would make every Activity.FieldChanged below ambiguous against the audit-trail entity.
// Program.cs aliases the same tracing type for the mirror-image reason: it needs Activity.Current and
// never touches the entity.
using Stopwatch = System.Diagnostics.Stopwatch;

namespace TicketManager.Application.Issues;

public sealed class IssueService(
    IIssueRepository issues,
    IProjectRepository projects,
    IActivityRepository activities,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<IssueService> logger
)
{
    public async Task<IssueResponse> CreateAsync(
        CreateIssueRequest request,
        Guid actorId,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();

        var projectKey = RequireText(request.ProjectKey, "projectKey", Project.KeyMaxLength);
        var type = RequireDefined(request.Type, "type");
        var title = RequireText(request.Title, "title", Issue.TitleMaxLength);
        // Defaulted before the check, not around it: Medium is a valid member, so an omitted priority
        // and a sent one take the same path and there is no branch where the range goes unchecked. The
        // type argument is spelled out because inference cannot reach T? from a non-nullable argument.
        var priority = RequireDefined<IssuePriority>(
            request.Priority ?? IssuePriority.Medium,
            "priority"
        );
        var parentKey = request.ParentKey is null
            ? null
            : RequireText(request.ParentKey, "parentKey", Issue.KeyMaxLength);

        // The whole create is one transaction, and the lock the project read takes has to still be
        // held when the increment below is written. Splitting it would let two concurrent creates read
        // the same sequence value, form the same key, and leave the loser's insert to be rejected by
        // the unique index as a 500.
        var response = await unitOfWork.ExecuteInTransactionAsync(
            async token =>
            {
                var project =
                    await projects.GetByKeyForUpdateAsync(projectKey, token)
                    ?? throw new NotFoundException($"Project {projectKey} not found.");

                // Resolved once and used for both Type and Id: the hierarchy rule is the domain's, but
                // loading the parent to judge against is I/O, so the caller fetches and the domain
                // decides.
                var parent = parentKey is null
                    ? null
                    : await issues.GetByKeyAsync(parentKey, token)
                        ?? throw new NotFoundException($"Parent issue {parentKey} not found.");

                var now = clock.GetUtcNow();

                var issue = Issue.Create(
                    project.NextIssueKey(),
                    project.Id,
                    type,
                    title,
                    request.Description,
                    priority,
                    actorId,
                    parent?.Type,
                    parent?.Id,
                    now
                );

                issues.Add(issue);
                activities.Add(Activity.Created(issue.Id, actorId, now));
                await unitOfWork.SaveChangesAsync(token);

                return IssueResponse.From(issue);
            },
            ct
        );

        logger.LogInformation(
            "Created {IssueKey} type {IssueType} in {ProjectKey}, ElapsedMs: {ElapsedMs}",
            response.Key,
            response.Type,
            projectKey,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        return response;
    }

    public async Task<PagedResponse<IssueSummary>> SearchAsync(
        IssueQuery query,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();
        var filter = ToFilter(query);

        var (matched, totalCount) = await issues.SearchAsync(filter, ct);
        var items = matched.Select(IssueSummary.From).ToList();

        // Logged, unlike GetAsync: the count and the requested page are what a wrong filter or a
        // wrong page shows up in, and neither is recoverable from the request-outcome line.
        logger.LogInformation(
            "Searched issues, {MatchCount} of {TotalCount} on page {Page} sized {PageSize} sorted {IssueSort}, ElapsedMs: {ElapsedMs}",
            items.Count,
            totalCount,
            filter.Page,
            filter.PageSize,
            filter.Sort,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        return new PagedResponse<IssueSummary>(items, filter.Page, filter.PageSize, totalCount);
    }

    // No log line and no Stopwatch: a read decides nothing, and the per-request outcome already comes
    // from UseSerilogRequestLogging. An Information line here would double every issue fetch.
    public async Task<IssueResponse> GetAsync(string key, CancellationToken ct) =>
        IssueResponse.From(await FindAsync(key, ct));

    public async Task<IssueResponse> UpdateAsync(
        string key,
        UpdateIssueRequest request,
        Guid actorId,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();
        var issue = await FindAsync(key, ct);

        // Trimmed here as well as in UpdateDetails, deliberately: the comparison below and the history
        // entry both have to be about the value that will actually be stored, or a title sent with
        // surrounding whitespace records a change from "x" to "  x  " and then stores "x".
        var title = request.Title.IsSet
            ? RequireText(request.Title.Value, "title", Issue.TitleMaxLength)
            : issue.Title;

        // Or() is right for these two because clearing them is legal; Title and Priority need the
        // explicit-null case rejected instead, which Or() cannot express.
        var description = request.Description.Or(issue.Description);
        var storyPoints = request.StoryPoints.Or(issue.StoryPoints);

        // RequireDefined rejects the explicit null too, which is what makes Or() wrong here: a
        // priority that was sent must carry a value, because there is nothing to clear it to.
        var priority = request.Priority.IsSet
            ? RequireDefined(request.Priority.Value, "priority")
            : issue.Priority;

        // null < 0 is false, so an absent or cleared estimate falls through untouched.
        if (storyPoints < 0)
        {
            throw new ValidationException("storyPoints cannot be negative.");
        }

        var changes = Diff(issue, title, description, priority, storyPoints);

        if (changes.Count == 0)
        {
            // Returns without saving, so UpdatedAt does not move and no history entry claims a field
            // went from a value to itself. A PATCH that repeats the current state is a legitimate
            // request with nothing to record.
            logger.LogInformation(
                "Updated {IssueKey} with no change, ElapsedMs: {ElapsedMs}",
                issue.Key,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds
            );

            return IssueResponse.From(issue);
        }

        var now = clock.GetUtcNow();
        issue.UpdateDetails(title, description, priority, storyPoints, now);

        foreach (var (field, oldValue, newValue) in changes)
        {
            activities.Add(
                Activity.FieldChanged(issue.Id, actorId, field, oldValue, newValue, now)
            );
        }

        await unitOfWork.SaveChangesAsync(ct);

        logger.LogInformation(
            "Updated {IssueKey} fields {ChangedFields}, ElapsedMs: {ElapsedMs}",
            issue.Key,
            changes.Select(change => change.Field).ToArray(),
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        return IssueResponse.From(issue);
    }

    public async Task<IssueResponse> TransitionAsync(
        string key,
        TransitionRequest request,
        Guid actorId,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();

        var target = RequireDefined(request.ToStatus, "toStatus");
        var issue = await FindAsync(key, ct);
        var from = issue.Status;
        var now = clock.GetUtcNow();

        // Not wrapped in try/catch. DomainException already carries the transition table's own message
        // naming both states, and the exception handler maps it to 409 - catching it here to log and
        // rethrow would produce the same stack twice, which is banned.
        issue.TransitionTo(target, now);

        activities.Add(
            Activity.FieldChanged(
                issue.Id,
                actorId,
                nameof(Issue.Status),
                from.ToString(),
                target.ToString(),
                now
            )
        );

        await unitOfWork.SaveChangesAsync(ct);

        // A success line, against the general no-success-logs rule: transitions are simultaneously the
        // audit trail and the debugging trail, and they are where the interesting bugs are.
        logger.LogInformation(
            "Transitioned {IssueKey} {FromStatus}→{ToStatus}, ElapsedMs: {ElapsedMs}",
            issue.Key,
            from,
            target,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        return IssueResponse.From(issue);
    }

    public async Task<IssueResponse> AssignAsync(
        string key,
        AssignRequest request,
        Guid actorId,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();
        var issue = await FindAsync(key, ct);

        if (request.AssigneeId == issue.AssigneeId)
        {
            logger.LogInformation(
                "Assigned {IssueKey} with no change, ElapsedMs: {ElapsedMs}",
                issue.Key,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds
            );

            return IssueResponse.From(issue);
        }

        // Checked before the insert rather than after the failure: assignee_id is a Restrict foreign
        // key, so an unknown id would abort SaveChangesAsync and surface as an unhandled 500 instead
        // of a 404 naming the user who does not exist.
        if (request.AssigneeId is { } assigneeId && !await users.ExistsAsync(assigneeId, ct))
        {
            throw new NotFoundException($"User {assigneeId} not found.");
        }

        var previous = issue.AssigneeId;
        var now = clock.GetUtcNow();

        issue.AssignTo(request.AssigneeId, now);

        activities.Add(
            Activity.FieldChanged(
                issue.Id,
                actorId,
                nameof(Issue.AssigneeId),
                previous?.ToString(),
                request.AssigneeId?.ToString(),
                now
            )
        );

        await unitOfWork.SaveChangesAsync(ct);

        // Logged at Information for the same reason as a transition: assignment changes are part of
        // the audit trail, not incidental success noise.
        logger.LogInformation(
            "Assigned {IssueKey} to {AssigneeId}, ElapsedMs: {ElapsedMs}",
            issue.Key,
            request.AssigneeId,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        return IssueResponse.From(issue);
    }

    public async Task<PagedResponse<ActivityResponse>> ListActivityAsync(
        string key,
        CancellationToken ct
    )
    {
        var started = Stopwatch.GetTimestamp();
        var issue = await FindAsync(key, ct);

        var items = (await activities.ListForIssueAsync(issue.Id, ct))
            .Select(ActivityResponse.From)
            .ToList();

        logger.LogInformation(
            "Listed {ActivityCount} history entries for {IssueKey}, ElapsedMs: {ElapsedMs}",
            items.Count,
            issue.Key,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        // Enveloped and unpaged, like UserService.ListAsync, and it stayed that way when paging
        // arrived on SearchAsync above: one issue's history is small in this application, and the
        // envelope is already the shape that change needs - so adding page and pageSize later is
        // additive rather than breaking. Recorded as a known limit in docs/architecture.md § Contracts
        // rather than left implicit.
        return new PagedResponse<ActivityResponse>(items, 1, items.Count, items.Count);
    }

    // Every optional value is resolved here rather than in the repository, so there is one place a
    // default lives and no chance of the boundary and the query disagreeing about what page 0 means.
    private static IssueFilter ToFilter(IssueQuery query)
    {
        // Blank is absent, not invalid: a cleared search box posts q= and asking for everything is a
        // legitimate request. Bounded against the title width because a longer needle cannot match a
        // title or a key, so the ceiling is the column's rather than a number invented here.
        var text = string.IsNullOrWhiteSpace(query.Q)
            ? null
            : RequireText(query.Q, "q", Issue.TitleMaxLength);

        var (assigneeId, unassignedOnly) = ParseAssignee(query.AssigneeId);

        var page = query.Page ?? 1;

        if (page < 1)
        {
            throw new ValidationException("page must be 1 or greater.");
        }

        var pageSize = query.PageSize ?? IssueQuery.DefaultPageSize;

        if (pageSize < 1 || pageSize > IssueQuery.MaxPageSize)
        {
            throw new ValidationException(
                $"pageSize must be between 1 and {IssueQuery.MaxPageSize}, but was {pageSize}."
            );
        }

        return new IssueFilter(
            text,
            OptionalDefined(query.Type, "type"),
            OptionalDefined(query.Status, "status"),
            assigneeId,
            unassignedOnly,
            query.EpicId,
            OptionalDefined(query.Priority, "priority"),
            // Spelled out for the reason CreateAsync gives: inference cannot reach T? from a
            // non-nullable argument. Defaulted before the check so both paths are range-checked.
            RequireDefined<IssueSort>(query.Sort ?? IssueSort.Newest, "sort"),
            page,
            pageSize
        );
    }

    // Three states out of one parameter: no filter, a named assignee, or explicitly nobody. The
    // rejected value is not echoed back - the field name is enough, and an unbounded query value in a
    // response body is the reflection docs/coding-standards.md § Security bounds elsewhere.
    private static (Guid? AssigneeId, bool UnassignedOnly) ParseAssignee(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (null, false);
        }

        var trimmed = value.Trim();

        if (trimmed.Equals(IssueQuery.Unassigned, StringComparison.OrdinalIgnoreCase))
        {
            return (null, true);
        }

        return Guid.TryParse(trimmed, out var assigneeId)
            ? (assigneeId, false)
            : throw new ValidationException(
                $"assigneeId must be a user id or '{IssueQuery.Unassigned}'."
            );
    }

    // The nullable sibling of RequireDefined, for a filter where absent legitimately means "do not
    // filter on this". The IsDefined half still applies: query binding goes through Enum.TryParse,
    // which accepts numbers just as JsonStringEnumConverter does, so ?status=99 arrives as a member
    // no switch handles.
    private static T? OptionalDefined<T>(T? value, string field)
        where T : struct, Enum => value is null ? null : RequireDefined(value, field);

    private async Task<Issue> FindAsync(string key, CancellationToken ct)
    {
        // Bounded before it reaches a query or an error message. An over-long key would match no row
        // regardless, but this is also what keeps the 404 detail from reflecting an arbitrary string
        // back at the caller.
        var issueKey = RequireText(key, "key", Issue.KeyMaxLength);

        return await issues.GetByKeyAsync(issueKey, ct)
            ?? throw new NotFoundException($"Issue {issueKey} not found.");
    }

    private static List<(string Field, string? OldValue, string? NewValue)> Diff(
        Issue issue,
        string title,
        string? description,
        IssuePriority priority,
        int? storyPoints
    )
    {
        var changes = new List<(string, string?, string?)>(4);

        if (title != issue.Title)
        {
            changes.Add((nameof(Issue.Title), issue.Title, title));
        }

        if (description != issue.Description)
        {
            changes.Add((nameof(Issue.Description), issue.Description, description));
        }

        if (priority != issue.Priority)
        {
            changes.Add((nameof(Issue.Priority), issue.Priority.ToString(), priority.ToString()));
        }

        if (storyPoints != issue.StoryPoints)
        {
            changes.Add(
                (nameof(Issue.StoryPoints), issue.StoryPoints?.ToString(), storyPoints?.ToString())
            );
        }

        return changes;
    }

    private static string RequireText(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ValidationException($"{field} is required.");
        }

        var trimmed = value.Trim();

        return trimmed.Length <= maxLength
            ? trimmed
            : throw new ValidationException(
                $"{field} must be {maxLength} characters or fewer, but was {trimmed.Length}."
            );
    }

    // Both halves matter and neither is redundant. Null covers the property being absent from the
    // body, which for an enum would otherwise bind to ordinal zero and silently mean Epic or Low.
    // IsDefined covers a number the JSON string-enum converter still accepts by default: (IssueType)99
    // reaches a HasConversion<string>() column as the literal "99" and every later read yields a value
    // no switch handles. -> docs/coding-standards.md § Security.
    private static T RequireDefined<T>(T? value, string field)
        where T : struct, Enum
    {
        if (value is not { } defined)
        {
            throw new ValidationException($"{field} is required.");
        }

        return Enum.IsDefined(defined)
            ? defined
            : throw new ValidationException(
                $"{field} '{defined}' is not a valid {typeof(T).Name}."
            );
    }
}
