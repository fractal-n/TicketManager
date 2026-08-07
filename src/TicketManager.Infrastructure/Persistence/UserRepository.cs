using Microsoft.EntityFrameworkCore;
using TicketManager.Application.Users;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence;

internal sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public async Task<User?> GetByEmailAsync(string email, CancellationToken ct)
    {
        // Normalised in C#, never in the predicate: ToLower() inside a Where fails EF translation
        // (docs/ops-runbook.md) and would discard the unique index on email.
        var normalised = email.Trim().ToLowerInvariant();

        return await db
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(user => user.Email == normalised, ct);
    }

    // No AsNoTracking: AnyAsync projects to EXISTS and materialises no entity to track.
    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct) =>
        await db.Users.AnyAsync(user => user.Id == id, ct);

    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken ct) =>
        await db
            .Users.AsNoTracking()
            .OrderBy(user => user.DisplayName)
            // Unique tiebreaker: DisplayName isn't unique, and a non-total order is a paging bug
            // no mocked repository can reveal.
            .ThenBy(user => user.Id)
            .ToListAsync(ct);
}
