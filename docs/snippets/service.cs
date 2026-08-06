// Application service. Copy the log placement and the comment density, not just the shape.
//
// Note: async because it touches EF through the repository; the domain calls inside it
// are synchronous. That split is the whole async policy in one file.
//
// This shape now exists for real in src/TicketManager.Application/Issues/IssueService.cs, which
// is the authority when the two disagree. SearchAsync at the bottom is the exception — it is
// still specification, and arrives with the rest of TM-006.

namespace TicketManager.Application.Issues;

public sealed class IssueService(
    IIssueRepository issues,
    IProjectRepository projects,
    IActivityRepository activities,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<IssueService> logger)
{
    public async Task<IssueResponse> CreateAsync(
        CreateIssueRequest request,
        Guid actorId,
        CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();

        // Validated here, in the service, and before the transaction opens. Every request
        // property is nullable because System.Text.Json enforces no non-nullable reference
        // type and binds an omitted enum to ordinal zero, so these checks are what stop a
        // body with no type from silently meaning Epic. Failing before BEGIN also means a
        // bad request never takes the row lock below.
        var projectKey = RequireText(request.ProjectKey, "projectKey", Project.KeyMaxLength);
        var type = RequireDefined(request.Type, "type");
        var title = RequireText(request.Title, "title", Issue.TitleMaxLength);

        // The whole create is ONE transaction, and this is the part to copy exactly.
        // GetByKeyForUpdateAsync takes a write lock on the project row, and that lock has to
        // still be held when NextIssueKey's increment is written — otherwise two concurrent
        // creates read the same sequence value, form the same key, and the loser's insert is
        // rejected by the unique index as a 500. A read-then-write outside a transaction
        // looks identical at every call site and fails only under contention.
        return await unitOfWork.ExecuteInTransactionAsync(
            async token =>
            {
                var project = await projects.GetByKeyForUpdateAsync(projectKey, token)
                    ?? throw new NotFoundException($"Project {projectKey} not found.");

                // Resolved once and reused for both Type and Id. The hierarchy rule belongs
                // to the domain, but loading the parent to judge against is I/O — so the
                // caller fetches and the domain decides.
                var parent = request.ParentKey is null
                    ? null
                    : await issues.GetByKeyAsync(request.ParentKey, token)
                        ?? throw new NotFoundException($"Parent {request.ParentKey} not found.");

                var now = clock.GetUtcNow();

                var issue = Issue.Create(
                    project.NextIssueKey(), project.Id, type, title, request.Description,
                    request.Priority ?? IssuePriority.Medium, actorId,
                    parent?.Type, parent?.Id, now);

                issues.Add(issue);
                activities.Add(Activity.Created(issue.Id, actorId, now));
                await unitOfWork.SaveChangesAsync(token);

                logger.LogInformation(
                    "Created {IssueKey} type {IssueType} in {ProjectKey}, ElapsedMs: {ElapsedMs}",
                    issue.Key, issue.Type, project.Key,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds);

                return IssueResponse.From(issue);
            },
            ct);

        // Nothing rolls back explicitly, and that is not an omission: a hierarchy violation
        // throws out of Issue.Create *after* NextIssueKey has already mutated the tracked
        // project, and disposing an uncommitted transaction rolls the increment back with it.
        // Without that, a rejected create would consume an issue key.
    }

    public async Task<IssueResponse> TransitionAsync(
        string key,
        IssueStatus toStatus,
        Guid actorId,
        CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();

        var issue = await issues.GetByKeyAsync(key, ct)
            ?? throw new NotFoundException($"Issue {key} not found.");

        var from = issue.Status;

        // Not wrapped in try/catch. DomainException carries the invariant's own message
        // and middleware maps it to 409 — catching it here to log and rethrow would
        // produce the same stack twice, which is banned.
        issue.TransitionTo(toStatus, clock.GetUtcNow());

        activities.Add(Activity.FieldChanged(
            issue.Id, actorId, nameof(Issue.Status),
            from.ToString(), toStatus.ToString(), clock.GetUtcNow()));

        await unitOfWork.SaveChangesAsync(ct);

        // A successful transition is logged deliberately, against the general
        // no-success-logs rule: transitions are simultaneously the audit trail and the
        // debugging trail, and they are where the interesting bugs are.
        logger.LogInformation(
            "Transitioned {IssueKey} {FromStatus}→{ToStatus}, ElapsedMs: {ElapsedMs}",
            key, from, toStatus,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return IssueResponse.From(issue);
    }

    public async Task<PagedResponse<IssueSummary>> SearchAsync(
        IssueQuery query,
        CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();

        var page = await issues.SearchAsync(query, ct);

        // Logged at Information with the filter shape, not the result rows. When a
        // search misbehaves this line is what tells you which query actually ran.
        logger.LogInformation(
            "Searched issues status={Status} assignee={AssigneeId} q={HasText} "
                + "page={Page} returned={Count} of {Total}, ElapsedMs: {ElapsedMs}",
            query.Status, query.AssigneeId, query.Text is not null,
            query.Page, page.Items.Count, page.TotalCount,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return page;
    }
}
