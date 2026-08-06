namespace TicketManager.Infrastructure.Persistence;

// The seeded admin's address, written down once. DatabaseSeeder builds the row from it and the
// dev-token endpoint falls back to it when no ?email= is given, so the two cannot drift into
// disagreeing about who `scripts/token.ps1` returns a token for.
public static class SeedUsers
{
    public const string AdminEmail = "alice@ticketmanager.local";
}
