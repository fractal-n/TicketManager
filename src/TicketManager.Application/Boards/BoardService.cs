using System.Diagnostics;
using Microsoft.Extensions.Logging;
using TicketManager.Application.Issues;
using TicketManager.Application.Projects;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;

namespace TicketManager.Application.Boards;

public sealed class BoardService(
    IIssueRepository issues,
    IProjectRepository projects,
    ILogger<BoardService> logger
)
{
    public async Task<BoardResponse> GetAsync(string projectKey, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var key = RequireProjectKey(projectKey);

        // GetByKeyAsync, not GetByKeyForUpdateAsync: the locking read exists for the issue-key
        // sequence and would block every concurrent create for the length of the board query.
        var project =
            await projects.GetByKeyAsync(key, ct)
            ?? throw new NotFoundException($"Project {key} not found.");

        var issuesInProject = await issues.ListForBoardAsync(project.Id, ct);

        // Built from the enum rather than by grouping what came back, which is what guarantees five
        // columns in workflow order with the empty ones present. Grouping the rows would silently
        // drop any status nobody is currently working in and leave the UI rendering four columns.
        // Where preserves the repository's ordering, so CreatedAt then Id survives into each column.
        var columns = Enum.GetValues<IssueStatus>()
            .Select(status => new BoardColumn(
                status,
                issuesInProject
                    .Where(issue => issue.Status == status)
                    .Select(IssueSummary.From)
                    .ToList()
            ))
            .ToList();

        logger.LogInformation(
            "Loaded board {ProjectKey} with {IssueCount} issues, ElapsedMs: {ElapsedMs}",
            project.Key,
            issuesInProject.Count,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds
        );

        // The project's stored key, not the caller's: a request for /boards/tm answers about TM.
        return new BoardResponse(project.Key, columns);
    }

    // Bounded before the query and before the message. An over-long key matches no row either way,
    // but the bound is what stops the 404 detail reflecting an arbitrary route segment back at the
    // caller. -> docs/coding-standards.md § Security.
    private static string RequireProjectKey(string projectKey)
    {
        if (string.IsNullOrWhiteSpace(projectKey))
        {
            throw new ValidationException("projectKey is required.");
        }

        var trimmed = projectKey.Trim();

        return trimmed.Length <= Project.KeyMaxLength
            ? trimmed
            : throw new ValidationException(
                $"projectKey must be {Project.KeyMaxLength} characters or fewer, but was {trimmed.Length}."
            );
    }
}
