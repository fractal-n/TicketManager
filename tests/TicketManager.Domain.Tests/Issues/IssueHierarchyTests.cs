using TicketManager.Domain.Issues;

namespace TicketManager.Domain.Tests.Issues;

public class IssueHierarchyTests
{
    private static readonly (IssueType Child, IssueType Parent)[] Documented =
    [
        (IssueType.Story, IssueType.Epic),
        (IssueType.Task, IssueType.Story),
        (IssueType.Bug, IssueType.Story),
    ];

    [Theory]
    [InlineData(IssueType.Epic)]
    [InlineData(IssueType.Story)]
    [InlineData(IssueType.Task)]
    [InlineData(IssueType.Bug)]
    public void EnsureValidParent_WithNoParent_IsValidForEveryType(IssueType child) =>
        Should.NotThrow(() => IssueHierarchy.EnsureValidParent(child, null));

    [Fact]
    public void EnsureValidParent_ForEveryDocumentedPairing_IsValid()
    {
        var rejected = Documented.Where(pair => Throws(pair.Child, pair.Parent));

        rejected.ShouldBeEmpty();
    }

    [Fact]
    public void EnsureValidParent_ForEveryOtherPairing_Throws()
    {
        // Exhaustive rather than a hand-picked negative set: the rule is "these three and nothing
        // else", and a sample would not notice a fourth pairing quietly becoming legal.
        var accepted =
            from child in Enum.GetValues<IssueType>()
            from parent in Enum.GetValues<IssueType>()
            where !Documented.Contains((child, parent)) && !Throws(child, parent)
            select (child, parent);

        accepted.ShouldBeEmpty();
    }

    [Fact]
    public void EnsureValidParent_ForAnEpicWithAParent_ThrowsNamingBothTypes()
    {
        var exception = Should.Throw<DomainException>(() =>
            IssueHierarchy.EnsureValidParent(IssueType.Epic, IssueType.Story)
        );

        exception.Message.ShouldContain(nameof(IssueType.Epic));
        exception.Message.ShouldContain(nameof(IssueType.Story));
    }

    private static bool Throws(IssueType child, IssueType parent)
    {
        try
        {
            IssueHierarchy.EnsureValidParent(child, parent);
            return false;
        }
        catch (DomainException)
        {
            return true;
        }
    }
}
