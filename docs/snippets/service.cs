// Application service. Copy the log placement and the comment density, not just the shape.
//
// Note: async because it touches EF through the repository; the domain calls inside it
// are synchronous. That split is the whole async policy in one file.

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

        var project = await projects.GetByKeyAsync(request.ProjectKey, ct)
            ?? throw new NotFoundException($"Project {request.ProjectKey} not found.");

        // Resolved once and reused for both Type and Id. The public API addresses issues
        // by key, so the parent's Guid is only available from this lookup.
        var parent = request.ParentKey is null
            ? null
            : await issues.GetByKeyAsync(request.ParentKey, ct)
                ?? throw new NotFoundException($"Parent {request.ParentKey} not found.");

        // NextIssueKey increments Project.IssueSequence. It must run inside the same
        // transaction as the insert below — a read-then-write across two round trips
        // hands the same key to two concurrent creates.
        var key = project.NextIssueKey();

        var issue = Issue.Create(
            key, project.Id, request.Type, request.Title, actorId,
            parent?.Type, parent?.Id, clock.GetUtcNow());

        issues.Add(issue);
        activities.Add(Activity.Created(issue.Id, actorId, clock.GetUtcNow()));
        await unitOfWork.SaveChangesAsync(ct);

        logger.LogInformation(
            "Created {IssueKey} type {IssueType} in {ProjectKey}, ElapsedMs: {ElapsedMs}",
            issue.Key, issue.Type, project.Key,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return IssueResponse.From(issue);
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
