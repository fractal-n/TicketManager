using TicketManager.Domain.Issues;

namespace TicketManager.Domain.Tests.Issues;

public class IssueWorkflowTests
{
    // The list architecture.md publishes, stated once. The two tests below read it in opposite
    // directions, which is what makes them a specification of the table rather than a sample of it.
    private static readonly (IssueStatus From, IssueStatus To)[] Documented =
    [
        (IssueStatus.Backlog, IssueStatus.Todo),
        (IssueStatus.Todo, IssueStatus.Backlog),
        (IssueStatus.Todo, IssueStatus.InProgress),
        (IssueStatus.InProgress, IssueStatus.Todo),
        (IssueStatus.InProgress, IssueStatus.InReview),
        (IssueStatus.InReview, IssueStatus.InProgress),
        (IssueStatus.InReview, IssueStatus.Done),
        (IssueStatus.Done, IssueStatus.Todo),
    ];

    [Fact]
    public void IsAllowed_ForEveryTransitionTheArchitectureDocuments_ReturnsTrue()
    {
        var rejected = Documented.Where(pair => !IssueWorkflow.IsAllowed(pair.From, pair.To));

        rejected.ShouldBeEmpty();
    }

    [Fact]
    public void IsAllowed_ForEveryOtherStatusPair_ReturnsFalse()
    {
        // Exhaustive over all 25 pairs, so an extra edge added to the table fails here rather than
        // shipping. It also pins that a status cannot transition to itself.
        var unexpected =
            from origin in Enum.GetValues<IssueStatus>()
            from target in Enum.GetValues<IssueStatus>()
            where IssueWorkflow.IsAllowed(origin, target) && !Documented.Contains((origin, target))
            select (origin, target);

        unexpected.ShouldBeEmpty();
    }

    [Fact]
    public void EnsureAllowed_ForAForbiddenTransition_ThrowsNamingBothStates()
    {
        var exception = Should.Throw<DomainException>(() =>
            IssueWorkflow.EnsureAllowed(IssueStatus.Backlog, IssueStatus.Done)
        );

        exception.Message.ShouldContain(nameof(IssueStatus.Backlog));
        exception.Message.ShouldContain(nameof(IssueStatus.Done));
    }
}
