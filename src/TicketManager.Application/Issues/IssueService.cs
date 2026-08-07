using Microsoft.Extensions.Logging;
using TicketManager.Application.Activities;
using TicketManager.Application.Common;
using TicketManager.Application.Projects;
using TicketManager.Application.Users;
using TicketManager.Domain.Activities;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;
// Aliased, not `using System.Diagnostics`: that namespace's Activity would collide with the
// audit-trail entity below. Program.cs aliases the same type the other way, for Activity.Current.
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
        // Defaulted before the check: Medium is valid, so both paths get range-checked. Type argument
        // spelled out because inference can't reach T? from a non-nullable argument.
        var priority = RequireDefined<IssuePriority>(
            request.Priority ?? IssuePriority.Medium,
            "priority"
        );
        var parentKey = request.ParentKey is null
            ? null
            : RequireText(request.ParentKey, "parentKey", Issue.KeyMaxLength);

        // One transaction: the lock from the project read must still be held at the increment below,
        // or two concurrent creates could form the same key and one insert 500s on the unique index.
        var response = await unitOfWork.ExecuteInTransactionAsync(
            async token =>
            {
                var project =
                    await projects.GetByKeyForUpdateAsync(projectKey, token)
                    ?? throw new NotFoundException($"Project {projectKey} not found.");

                // Parent's Type and Id both come from one load: the hierarchy rule is the domain's, but
                // fetching the parent to judge against is I/O, so the caller fetches and the domain decides.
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

        // Logged, unlike GetAsync: a wrong filter or page only shows up in this count/page pair.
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

    // No log line or Stopwatch: a read decides nothing, and UseSerilogRequestLogging already covers it.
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

        // Trimmed here too, not just in UpdateDetails: the diff below and the history entry must compare
        // the value that will actually be stored, or whitespace produces a phantom change.
        var title = request.Title.IsSet
            ? RequireText(request.Title.Value, "title", Issue.TitleMaxLength)
            : issue.Title;

        // Or() fits these two because clearing is legal; Title/Priority reject an explicit null instead.
        var description = request.Description.Or(issue.Description);
        var storyPoints = request.StoryPoints.Or(issue.StoryPoints);

        // RequireDefined rejects explicit null too: a sent priority must carry a value, nothing to clear it to.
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
            // Returns without saving: UpdatedAt shouldn't move and no history entry should claim a
            // field changed to itself when the PATCH just repeats current state.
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

        // Not try/catch: the exception handler already maps DomainException to 409; catching here to
        // log-and-rethrow would violate CLAUDE.md rule 6.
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

        // Logged at Information - transitions are the audit trail. -> docs/coding-standards.md § Logging.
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

        // Checked before the insert: assignee_id is a Restrict FK, so an unknown id would abort
        // SaveChangesAsync as a 500 instead of a clean 404.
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

        // Same reason as a transition: part of the audit trail, not incidental success noise.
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

        // Enveloped and unpaged, like UserService.ListAsync: one issue's history is small enough that
        // paging is ceremony, and the shape makes adding Page/PageSize additive later.
        // -> docs/architecture.md § Contracts.
        return new PagedResponse<ActivityResponse>(items, 1, items.Count, items.Count);
    }

    // Every optional value resolved here, not in the repository, so boundary and query can't disagree
    // about a default.
    private static IssueFilter ToFilter(IssueQuery query)
    {
        // Blank means absent, not invalid: a cleared search box is a legitimate "match everything"
        // request. Bounded by the title width since nothing longer could match a title or key anyway.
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
            // Same reason as CreateAsync above.
            RequireDefined<IssueSort>(query.Sort ?? IssueSort.Newest, "sort"),
            page,
            pageSize
        );
    }

    // Three states from one parameter: no filter, a named assignee, or explicitly nobody. The rejected
    // value isn't echoed back - the field name is enough. -> docs/coding-standards.md § Security.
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

    // Nullable sibling of RequireDefined: absent means "don't filter". IsDefined still applies since
    // query binding accepts numbers same as the body path. -> docs/coding-standards.md § Security.
    private static T? OptionalDefined<T>(T? value, string field)
        where T : struct, Enum => value is null ? null : RequireDefined(value, field);

    private async Task<Issue> FindAsync(string key, CancellationToken ct)
    {
        // Bounded before it reaches the query or the error message - also what keeps the 404 detail
        // from reflecting an arbitrary string back at the caller.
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

    // Null covers an absent property (which would bind to ordinal zero and silently mean the wrong
    // member); IsDefined covers a number the string converter still accepts - (IssueType)99 persists as
    // literal "99" and no switch later handles it. -> docs/coding-standards.md § Security.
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
