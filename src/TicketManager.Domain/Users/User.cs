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

    // No registration endpoint exists - every user comes from the seeder. The id is supplied,
    // not generated, so it stays stable across a volume reset for reproducible seeded evidence.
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
