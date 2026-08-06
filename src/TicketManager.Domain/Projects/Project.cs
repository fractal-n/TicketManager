namespace TicketManager.Domain.Projects;

/// <summary>A container of issues, and the source of their keys.</summary>
public sealed class Project
{
    private Project() { } // EF materialisation

    // ProjectConfiguration sets the column width from this, and request validation bounds the
    // incoming project key against it. Ten, not the twenty an issue key gets: an issue key is a
    // project key plus a dash and a number.
    public const int KeyMaxLength = 10;

    public Guid Id { get; private set; }
    public string Key { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public int IssueSequence { get; private set; }

    public static Project Create(Guid id, string key, string name) =>
        new()
        {
            Id = id,
            Key = key.Trim().ToUpperInvariant(),
            Name = name.Trim(),
            IssueSequence = 0,
        };

    /// <summary>
    /// Consumes the next number in the project's sequence and returns the issue key it forms.
    /// Mutating: the caller must persist this project in the same transaction as the issue it
    /// names, or two concurrent creates receive the same key.
    /// </summary>
    public string NextIssueKey()
    {
        IssueSequence++;
        return $"{Key}-{IssueSequence}";
    }
}
