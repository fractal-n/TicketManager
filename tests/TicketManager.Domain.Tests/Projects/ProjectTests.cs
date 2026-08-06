using TicketManager.Domain.Projects;

namespace TicketManager.Domain.Tests.Projects;

public class ProjectTests
{
    [Fact]
    public void Create_Always_NormalisesTheKeyToUppercase()
    {
        var project = Project.Create(Guid.CreateVersion7(), "tm", "TicketManager");

        project.Key.ShouldBe("TM");
    }

    [Fact]
    public void NextIssueKey_OnAFreshProject_ReturnsTheFirstKey()
    {
        var project = NewProject();

        project.NextIssueKey().ShouldBe("TM-1");
    }

    [Fact]
    public void NextIssueKey_CalledRepeatedly_NeverRepeatsAKey()
    {
        var project = NewProject();

        var keys = Enumerable.Range(0, 3).Select(_ => project.NextIssueKey()).ToList();

        keys.ShouldBe(["TM-1", "TM-2", "TM-3"]);
    }

    [Fact]
    public void NextIssueKey_Always_AdvancesTheSequenceItPersists()
    {
        // The returned key and the stored sequence have to agree, because the sequence is what the
        // next caller reads. A key handed out without the increment being saved duplicates it.
        var project = NewProject();

        project.NextIssueKey();
        project.NextIssueKey();

        project.IssueSequence.ShouldBe(2);
    }

    private static Project NewProject() =>
        Project.Create(Guid.CreateVersion7(), "TM", "TicketManager");
}
