using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Projects;
using TicketManager.Domain.Projects;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class ProjectRepository(AppDbContext db) : IProjectRepository
{
    public async Task<Project?> GetByKeyForUpdateAsync(string key, CancellationToken ct)
    {
        // Normalised here for the reason IssueRepository gives: Project.Create stores the key
        // upper-cased, so a request carrying "tm" names a project that exists.
        var normalised = key.Trim().ToUpperInvariant();

        // FromSql, NEVER FromSqlRaw. This overload takes a FormattableString and emits a bound
        // parameter; the raw one takes a string and would concatenate `normalised` - a value that
        // arrived in a request body - straight into the statement text. The names differ by three
        // characters, both compile, and both look identical at this call site.
        // -> CLAUDE.md rule 10, docs/coding-standards.md § Security.
        //
        // ToListAsync rather than FirstOrDefaultAsync: composing any LINQ operator onto raw SQL makes
        // EF wrap it as SELECT ... FROM (<raw>) AS t LIMIT 1, which changes the scope FOR UPDATE
        // applies to. Uncomposed, the statement reaches Postgres verbatim. `key` is uniquely indexed,
        // so at most one row returns and taking the first in memory costs nothing.
        //
        // Tracked, which is what makes this worth doing at all: the caller mutates the returned entity
        // through Project.NextIssueKey() and the increment has to be part of the same SaveChangesAsync
        // as the issue insert.
        var locked = await db
            .Projects.FromSql($"SELECT * FROM projects WHERE key = {normalised} FOR UPDATE")
            .ToListAsync(ct);

        return locked.FirstOrDefault();
    }

    public async Task<Project?> GetByKeyAsync(string key, CancellationToken ct)
    {
        var normalised = key.Trim().ToUpperInvariant();

        // Plain LINQ and AsNoTracking, unlike the method above: there is no sequence to protect here,
        // so there is no FOR UPDATE to keep out of a composed query and nothing for the change tracker
        // to hold. Reusing the locking read for a board load would serialise every create behind it.
        return await db
            .Projects.AsNoTracking()
            .FirstOrDefaultAsync(project => project.Key == normalised, ct);
    }
}
