namespace TicketManager.Infrastructure.Persistence;

// Written once: DatabaseSeeder and the dev-token endpoint's ?email= fallback both read this,
// so they can't drift on who `scripts/token.ps1` returns a token for.
public static class SeedUsers
{
    public const string AdminEmail = "alice@ticketmanager.local";
}
