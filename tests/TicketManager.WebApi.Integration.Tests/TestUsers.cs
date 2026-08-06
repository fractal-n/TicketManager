using TicketManager.Domain.Users;
using TicketManager.Infrastructure.Security;

namespace TicketManager.WebApi.Integration.Tests;

// The seeded admin, rebuilt in-process. Same id and email as DatabaseSeeder writes, so a claim
// asserted here means the same thing as one read off the running stack.
internal static class TestUsers
{
    internal static readonly Guid AdminId = new("0199a000-0000-7000-8000-000000000001");

    internal const string AdminEmail = "alice@ticketmanager.local";
    internal const string AdminDisplayName = "Alice Adams";
    internal const string AdminPassword = "Password123!";

    // Hashed by the real PasswordHasher, not a stub. That is deliberate and load-bearing: there is
    // no Infrastructure test project, so a login test against this user is the only thing that
    // exercises Hash and Verify against each other.
    internal static User Admin() =>
        User.Create(
            AdminId,
            AdminEmail,
            AdminDisplayName,
            new PasswordHasher().Hash(AdminPassword)
        );
}
