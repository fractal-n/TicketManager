using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Projects;
using TicketManager.Domain.Projects;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class ProjectRepository(AppDbContext db) : IProjectRepository
{
    public async Task<Project?> GetByKeyForUpdateAsync(string key, CancellationToken ct)
    {
        // Project.Create stores the key upper-cased, so a request carrying "tm" must normalise
        // to match.
        var normalised = key.Trim().ToUpperInvariant();

        // FromSql, NEVER FromSqlRaw: this overload emits a bound parameter, the raw one would
        // concatenate `normalised` (a request-body value) into the statement text. Both compile,
        // both look identical here. -> CLAUDE.md rule 10, docs/coding-standards.md § Security.
        //
        // ToListAsync, not FirstOrDefaultAsync: composing LINQ onto raw SQL makes EF wrap it as
        // SELECT ... FROM (<raw>) AS t LIMIT 1, changing what FOR UPDATE locks. Uncomposed, the
        // statement reaches Postgres verbatim; `key` is uniquely indexed so at most one row returns.
        //
        // Tracked, which is what makes this worth doing: the caller mutates the entity through
        // Project.NextIssueKey(), and the increment must share the issue insert's SaveChangesAsync.
        var locked = await db
            .Projects.FromSql($"SELECT * FROM projects WHERE key = {normalised} FOR UPDATE")
            .ToListAsync(ct);

        return locked.FirstOrDefault();
    }

    public async Task<Project?> GetByKeyAsync(string key, CancellationToken ct)
    {
        var normalised = key.Trim().ToUpperInvariant();

        // Plain LINQ and AsNoTracking, unlike above: nothing here needs FOR UPDATE, and reusing
        // the locking read for a board load would serialise every create behind it.
        return await db
            .Projects.AsNoTracking()
            .FirstOrDefaultAsync(project => project.Key == normalised, ct);
    }
}
