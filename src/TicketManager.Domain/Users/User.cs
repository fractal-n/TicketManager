namespace TicketManager.Domain.Users;

/// <summary>A person who can report, be assigned, and act on issues.</summary>
public sealed class User
{
    private User() { } // EF materialisation

    public Guid Id { get; private set; }
    public string Email { get; private set; } = null!;
    public string DisplayName { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public bool IsActive { get; private set; }

    // The id is supplied rather than generated here. There is no registration endpoint — every user
    // comes from the seeder — and a stable id keeps assignee and reporter references identical
    // across a volume reset, which is what makes seeded evidence reproducible.
    public static User Create(Guid id, string email, string displayName, string passwordHash) =>
        new()
        {
            Id = id,
            Email = email.Trim().ToLowerInvariant(),
            DisplayName = displayName.Trim(),
            PasswordHash = passwordHash,
            IsActive = true,
        };
}
