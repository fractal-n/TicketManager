namespace TicketManager.Domain.Issues;

/// <summary>
/// The status transition table. Anything not listed here is rejected, so this type is the single
/// answer to "why did that transition 409".
/// </summary>
public static class IssueWorkflow
{
    private static readonly Dictionary<IssueStatus, IssueStatus[]> Allowed = new()
    {
        [IssueStatus.Backlog] = [IssueStatus.Todo],
        [IssueStatus.Todo] = [IssueStatus.Backlog, IssueStatus.InProgress],
        [IssueStatus.InProgress] = [IssueStatus.Todo, IssueStatus.InReview],
        [IssueStatus.InReview] = [IssueStatus.InProgress, IssueStatus.Done],
        [IssueStatus.Done] = [IssueStatus.Todo], // reopen
    };

    public static bool IsAllowed(IssueStatus from, IssueStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static void EnsureAllowed(IssueStatus from, IssueStatus to)
    {
        if (!IsAllowed(from, to))
        {
            // Naming both states matters: "invalid transition" sends the reader to the table;
            // "Backlog to Done" tells them the answer.
            throw new DomainException($"Cannot transition from {from} to {to}.");
        }
    }
}
