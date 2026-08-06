using Microsoft.EntityFrameworkCore;
using TicketManager.Domain.Activities;
using TicketManager.Domain.Issues;
using TicketManager.Domain.Projects;
using TicketManager.Domain.Users;
using TicketManager.Infrastructure.Security;

namespace TicketManager.Infrastructure.Persistence;

internal sealed record SeedSummary(
    bool AlreadySeeded,
    int UserCount,
    string ProjectKey,
    int IssueCount
);

internal sealed class DatabaseSeeder(
    AppDbContext db,
    PasswordHasher passwordHasher,
    TimeProvider clock
)
{
    // Ids are fixed rather than generated, so a volume reset produces the same assignee and reporter
    // values and a probe recorded in one validation.md still means something in the next. Id and
    // identity live in one row because AssigneeIndex below indexes this array - two parallel arrays
    // would put a silent off-by-one between a user's id and their email.
    private static readonly SeedUser[] Users =
    [
        new(
            new Guid("0199a000-0000-7000-8000-000000000001"),
            "alice@ticketmanager.local",
            "Alice Adams"
        ),
        new(
            new Guid("0199a000-0000-7000-8000-000000000002"),
            "bob@ticketmanager.local",
            "Bob Baker"
        ),
        new(
            new Guid("0199a000-0000-7000-8000-000000000003"),
            "carol@ticketmanager.local",
            "Carol Chen"
        ),
    ];

    private static readonly Guid ProjectId = new("0199a000-0000-7000-8000-00000000000a");

    // .local is reserved, so none of these resolves to a real mailbox. The shared password is
    // documented in docs/development-guide.md; this database is disposable by design.
    private const string SeedPassword = "Password123!";

    // ParentIndex refers to an earlier row in this same table, which is why the Epics come first.
    private static readonly IssueSeed[] Issues =
    [
        new(
            IssueType.Epic,
            "Board and backlog experience",
            IssuePriority.High,
            IssueStatus.InProgress,
            AssigneeIndex: 0,
            ParentIndex: null,
            "Everything a team touches daily: the board, the backlog, and moving work between them."
        ),
        new(
            IssueType.Epic,
            "Platform foundations",
            IssuePriority.Medium,
            IssueStatus.InProgress,
            AssigneeIndex: 1,
            ParentIndex: null,
            "Persistence, observability, and the startup sequence the rest of the system debugs through."
        ),
        new(
            IssueType.Story,
            "Drag a card between columns",
            IssuePriority.High,
            IssueStatus.Todo,
            AssigneeIndex: 0,
            ParentIndex: 0,
            "A cross-column drag is a plain status transition; there is no within-column ordering."
        ),
        new(
            IssueType.Story,
            "Filter the backlog by assignee",
            IssuePriority.Medium,
            IssueStatus.Backlog,
            AssigneeIndex: null,
            ParentIndex: 0,
            null
        ),
        new(
            IssueType.Story,
            "Log the boot sequence as discrete stages",
            IssuePriority.Critical,
            IssueStatus.Done,
            AssigneeIndex: 1,
            ParentIndex: 1,
            "A failure has to name the stage it stopped at, or the log answers nothing."
        ),
        new(
            IssueType.Story,
            "Seed a demonstrable dataset",
            IssuePriority.Medium,
            IssueStatus.InReview,
            AssigneeIndex: 2,
            ParentIndex: 1,
            null
        ),
        new(
            IssueType.Task,
            "Add the transition table to the domain",
            IssuePriority.High,
            IssueStatus.Done,
            AssigneeIndex: 0,
            ParentIndex: 2,
            null
        ),
        new(
            IssueType.Task,
            "Render the board columns",
            IssuePriority.Medium,
            IssueStatus.InProgress,
            AssigneeIndex: 2,
            ParentIndex: 2,
            null
        ),
        new(
            IssueType.Bug,
            "Filter resets when the page reloads",
            IssuePriority.Low,
            IssueStatus.Backlog,
            AssigneeIndex: null,
            ParentIndex: 3,
            null
        ),
        new(
            IssueType.Task,
            "Write the rolling file sink",
            IssuePriority.Medium,
            IssueStatus.InReview,
            AssigneeIndex: 1,
            ParentIndex: 4,
            null
        ),
        new(
            IssueType.Bug,
            "Health check reports Healthy before migrations finish",
            IssuePriority.Critical,
            IssueStatus.Todo,
            AssigneeIndex: 1,
            ParentIndex: 4,
            null
        ),
        new(
            IssueType.Task,
            "Stagger seeded timestamps",
            IssuePriority.Low,
            IssueStatus.Backlog,
            AssigneeIndex: null,
            ParentIndex: 5,
            null
        ),
    ];

    public async Task<SeedSummary> SeedAsync(CancellationToken ct)
    {
        if (await db.Projects.AnyAsync(ct))
        {
            return new SeedSummary(
                AlreadySeeded: true,
                await db.Users.CountAsync(ct),
                // Ordered even though the seeder creates exactly one project. An unordered First is
                // the same non-deterministic-query family as paging without a tiebreaker, and EF
                // warns about it on every boot - which spends the clean boot log this unit exists
                // to produce.
                await db
                    .Projects.OrderBy(project => project.Key)
                    .Select(project => project.Key)
                    .FirstAsync(ct),
                await db.Issues.CountAsync(ct)
            );
        }

        var now = clock.GetUtcNow();

        var users = Users
            .Select(user =>
                User.Create(
                    user.Id,
                    user.Email,
                    user.DisplayName,
                    passwordHasher.Hash(SeedPassword)
                )
            )
            .ToList();

        var project = Project.Create(ProjectId, "TM", "TicketManager");

        db.Users.AddRange(users);
        db.Projects.Add(project);

        var created = new List<Issue>(Issues.Length);

        foreach (var (index, seed) in Issues.Index())
        {
            var parent = seed.ParentIndex is { } parentIndex ? created[parentIndex] : null;
            var reporter = Users[index % Users.Length].Id;

            // Oldest first, six hours apart, so the newest still predates every transition below it
            // and CreatedAt ordering means something before any query exists to sort by it.
            var createdAt = now.AddHours(-(Issues.Length - index) * 6);

            var issue = Issue.Create(
                project.NextIssueKey(),
                project.Id,
                seed.Type,
                seed.Title,
                seed.Description,
                seed.Priority,
                reporter,
                parent?.Type,
                parent?.Id,
                createdAt
            );

            db.Issues.Add(issue);
            db.Activities.Add(Activity.Created(issue.Id, reporter, createdAt));

            if (seed.AssigneeIndex is { } assigneeIndex)
            {
                var assignee = Users[assigneeIndex].Id;
                var assignedAt = createdAt.AddMinutes(30);

                issue.AssignTo(assignee, assignedAt);
                db.Activities.Add(
                    Activity.FieldChanged(
                        issue.Id,
                        reporter,
                        nameof(Issue.AssigneeId),
                        null,
                        assignee.ToString(),
                        assignedAt
                    )
                );
            }

            // Walked through TransitionTo rather than assigned. Seeding is the only place the
            // workflow table runs at boot, so a wrong edge fails the container here instead of
            // waiting for the first request that happens to take that path.
            var step = 1;
            foreach (var target in PathTo(seed.Status))
            {
                var occurredAt = createdAt.AddHours(step++);
                var from = issue.Status;

                issue.TransitionTo(target, occurredAt);
                db.Activities.Add(
                    Activity.FieldChanged(
                        issue.Id,
                        reporter,
                        nameof(Issue.Status),
                        from.ToString(),
                        target.ToString(),
                        occurredAt
                    )
                );
            }

            created.Add(issue);
        }

        await db.SaveChangesAsync(ct);

        return new SeedSummary(AlreadySeeded: false, users.Count, project.Key, created.Count);
    }

    private static IReadOnlyList<IssueStatus> PathTo(IssueStatus target) =>
        target switch
        {
            IssueStatus.Backlog => [],
            IssueStatus.Todo => [IssueStatus.Todo],
            IssueStatus.InProgress => [IssueStatus.Todo, IssueStatus.InProgress],
            IssueStatus.InReview =>
            [
                IssueStatus.Todo,
                IssueStatus.InProgress,
                IssueStatus.InReview,
            ],
            IssueStatus.Done =>
            [
                IssueStatus.Todo,
                IssueStatus.InProgress,
                IssueStatus.InReview,
                IssueStatus.Done,
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown status."),
        };

    private sealed record SeedUser(Guid Id, string Email, string DisplayName);

    private sealed record IssueSeed(
        IssueType Type,
        string Title,
        IssuePriority Priority,
        IssueStatus Status,
        int? AssigneeIndex,
        int? ParentIndex,
        string? Description
    );
}
