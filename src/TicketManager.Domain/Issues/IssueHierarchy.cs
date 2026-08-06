namespace TicketManager.Domain.Issues;

/// <summary>The parenting rule: <c>Epic -&gt; Story -&gt; (Task | Bug)</c>, every parent optional.</summary>
public static class IssueHierarchy
{
    public static void EnsureValidParent(IssueType child, IssueType? parent)
    {
        // Every parent is optional, for every type - an orphan Task is valid.
        if (parent is null)
        {
            return;
        }

        var valid = child switch
        {
            IssueType.Epic => false, // an Epic never has a parent
            IssueType.Story => parent is IssueType.Epic,
            IssueType.Task or IssueType.Bug => parent is IssueType.Story,
            _ => false,
        };

        if (!valid)
        {
            throw new DomainException($"A {child} cannot have a {parent} as its parent.");
        }
    }
}
